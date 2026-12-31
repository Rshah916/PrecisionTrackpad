using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PrecisionTrackpad
{
    static class Protocol
    {
        public static readonly Guid ServiceUuid = new Guid("7a4c2f10-9b3e-4d85-a16c-2e5f8b0c4d91");
        public const byte Magic = 0xAA;
        public const byte Version = 1;

        public const byte MsgHello = 0x01;
        public const byte MsgAck = 0x02;
        public const byte MsgPing = 0x03;
        public const byte MsgPong = 0x04;

        public const byte MsgMove = 0x10;
        public const byte MsgButton = 0x11;
        public const byte MsgScroll = 0x12;
        public const byte MsgZoom = 0x13;
        public const byte MsgGesture = 0x14;
        public const byte MsgKey = 0x15;
        public const byte MsgText = 0x16;
        public const byte MsgMedia = 0x17;
        public const byte MsgDisconnect = 0x18;

        public const byte BtnLeft = 0;
        public const byte BtnRight = 1;
        public const byte BtnMiddle = 2;
        public const byte BtnBack = 3;
        public const byte BtnForward = 4;

        public const byte BtnUp = 0;
        public const byte BtnDown = 1;
        public const byte BtnClick = 2;
        public const byte BtnDoubleClick = 3;

        public const byte PhaseInstant = 0;
        public const byte PhaseBegin = 1;
        public const byte PhaseUpdate = 2;
        public const byte PhaseEnd = 3;

        public const byte GestTap1 = 0x01;
        public const byte GestTap2 = 0x02;
        public const byte GestTap3 = 0x03;
        public const byte GestTap4 = 0x04;
        public const byte GestSwipe3Up = 0x05;
        public const byte GestSwipe3Down = 0x06;
        public const byte GestSwipe3Left = 0x07;
        public const byte GestSwipe3Right = 0x08;
        public const byte GestSwipe4Up = 0x09;
        public const byte GestSwipe4Down = 0x0A;
        public const byte GestSwipe4Left = 0x0B;
        public const byte GestSwipe4Right = 0x0C;
        public const byte GestEdgeLeft = 0x0D;
        public const byte GestEdgeRight = 0x0E;
        public const byte GestEdgeTop = 0x0F;
        public const byte GestRotate = 0x12;

        public const byte MediaPlayPause = 1;
        public const byte MediaNext = 2;
        public const byte MediaPrev = 3;
        public const byte MediaStop = 4;
        public const byte MediaVolUp = 5;
        public const byte MediaVolDown = 6;
        public const byte MediaMute = 7;
        public const byte MediaScreenshot = 8;
        public const byte MediaLock = 9;
        public const byte MediaTaskView = 10;
        public const byte MediaDesktop = 11;
        public const byte MediaEmoji = 12;
        public const byte MediaEscape = 13;
        public const byte MediaEnter = 14;
        public const byte MediaBackspace = 15;
    }

    sealed class PacketFrame
    {
        public byte Type;
        public byte[] Payload;

        public PacketFrame(byte type, byte[] payload)
        {
            Type = type;
            Payload = payload ?? new byte[0];
        }
    }

    sealed class PacketCodec
    {
        private readonly List<byte> _buf = new List<byte>(512);

        public static byte ComputeChecksum(byte type, byte[] payload, int offset, int length)
        {
            byte cs = (byte)(type ^ (byte)length);
            for (int i = 0; i < length; i++)
            {
                cs ^= payload[offset + i];
            }
            return cs;
        }

        public static byte[] Encode(byte type, byte[] payload)
        {
            int len = payload == null ? 0 : payload.Length;
            if (len > 255) throw new ArgumentException("Payload exceeds 255 bytes.");
            byte[] frame = new byte[len + 4];
            frame[0] = Protocol.Magic;
            frame[1] = type;
            frame[2] = (byte)len;
            if (len > 0)
            {
                Buffer.BlockCopy(payload, 0, frame, 3, len);
            }
            frame[3 + len] = ComputeChecksum(type, payload ?? frame, payload == null ? 0 : 0, len);
            return frame;
        }

        public List<PacketFrame> Feed(byte[] data, int count)
        {
            List<PacketFrame> frames = new List<PacketFrame>();
            for (int i = 0; i < count; i++)
            {
                _buf.Add(data[i]);
            }

            int pos = 0;
            while (pos < _buf.Count)
            {
                if (_buf[pos] != Protocol.Magic)
                {
                    pos++;
                    continue;
                }
                if (_buf.Count - pos < 4)
                {
                    break;
                }
                byte type = _buf[pos + 1];
                int len = _buf[pos + 2];
                int frameLen = len + 4;
                if (_buf.Count - pos < frameLen)
                {
                    break;
                }

                byte[] payload = new byte[len];
                if (len > 0)
                {
                    _buf.CopyTo(pos + 3, payload, 0, len);
                }
                byte expected = ComputeChecksum(type, payload, 0, len);
                byte actual = _buf[pos + 3 + len];
                if (expected == actual)
                {
                    frames.Add(new PacketFrame(type, payload));
                    pos += frameLen;
                }
                else
                {
                    // Corrupted frame; resync starting after this magic byte
                    pos++;
                }
            }

            if (pos > 0)
            {
                _buf.RemoveRange(0, pos);
            }
            if (_buf.Count > 4096)
            {
                _buf.Clear();
            }
            return frames;
        }

        public void Reset()
        {
            _buf.Clear();
        }
    }

    static class GestureActions
    {
        public const string Disabled = "Disabled";
        public const string LeftClick = "Left Click";
        public const string RightClick = "Right Click";
        public const string MiddleClick = "Middle Click";
        public const string BrowserBack = "Browser Back (Alt+Left)";
        public const string BrowserForward = "Browser Forward (Alt+Right)";
        public const string Search = "Search (Win+S)";
        public const string QuickSettings = "Quick Settings (Win+A)";
        public const string Notifications = "Notifications (Win+N)";
        public const string Widgets = "Widgets (Win+W)";
        public const string TaskView = "Task View (Win+Tab)";
        public const string ShowDesktop = "Show Desktop (Win+D)";
        public const string AltTabSwitcher = "App Switcher (Alt+Tab)";
        public const string AltTabPrev = "Previous App (Alt+Shift+Tab)";
        public const string DesktopNext = "Next Virtual Desktop";
        public const string DesktopPrev = "Previous Virtual Desktop";
        public const string MaximizeWindow = "Maximize / Snap Up (Win+Up)";
        public const string MinimizeWindow = "Minimize Window (Win+Down)";
        public const string SnapLeft = "Snap Window Left (Win+Left)";
        public const string SnapRight = "Snap Window Right (Win+Right)";
        public const string CloseTab = "Close Tab (Ctrl+W)";
        public const string NewTab = "New Tab (Ctrl+T)";
        public const string Copy = "Copy (Ctrl+C)";
        public const string Paste = "Paste (Ctrl+V)";
        public const string Undo = "Undo (Ctrl+Z)";
        public const string PlayPause = "Play / Pause Media";
        public const string Mute = "Mute / Unmute Audio";
        public const string Screenshot = "Snipping Tool (Win+Shift+S)";
        public const string LockPc = "Lock PC (Win+L)";

        public static readonly string[] All = new string[]
        {
            Disabled,
            LeftClick,
            RightClick,
            MiddleClick,
            BrowserBack,
            BrowserForward,
            Search,
            QuickSettings,
            Notifications,
            Widgets,
            TaskView,
            ShowDesktop,
            AltTabSwitcher,
            AltTabPrev,
            DesktopNext,
            DesktopPrev,
            MaximizeWindow,
            MinimizeWindow,
            SnapLeft,
            SnapRight,
            CloseTab,
            NewTab,
            Copy,
            Paste,
            Undo,
            PlayPause,
            Mute,
            Screenshot,
            LockPc
        };
    }

    sealed class AppConfig
    {
        public double CursorSpeed = 1.35;
        public bool PointerAcceleration = true;
        public double ScrollSpeed = 1.0;
        public bool NaturalScroll = true;
        public double ZoomSpeed = 1.0;
        public bool ContinuousAltTab = true;
        public bool SwapButtons = false;
        public bool MinimizeToTray = true;
        public bool StartMinimized = false;
        public bool AutoStartWindows = false;

        public string ActTap2 = GestureActions.RightClick;
        public string ActTap3 = GestureActions.Search;
        public string ActTap4 = GestureActions.QuickSettings;
        public string ActSwipe3Up = GestureActions.TaskView;
        public string ActSwipe3Down = GestureActions.ShowDesktop;
        public string ActSwipe3Left = GestureActions.AltTabPrev;
        public string ActSwipe3Right = GestureActions.AltTabSwitcher;
        public string ActSwipe4Up = GestureActions.TaskView;
        public string ActSwipe4Down = GestureActions.ShowDesktop;
        public string ActSwipe4Left = GestureActions.DesktopNext;
        public string ActSwipe4Right = GestureActions.DesktopPrev;
        public string ActEdgeLeft = GestureActions.BrowserBack;
        public string ActEdgeRight = GestureActions.Notifications;
        public string ActEdgeTop = GestureActions.MaximizeWindow;

        public static string DefaultPath
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "PrecisionTrackpad");
                return Path.Combine(dir, "config.ini");
            }
        }

        public string GetGestureAction(byte gestureId)
        {
            switch (gestureId)
            {
                case Protocol.GestTap1: return GestureActions.LeftClick;
                case Protocol.GestTap2: return ActTap2;
                case Protocol.GestTap3: return ActTap3;
                case Protocol.GestTap4: return ActTap4;
                case Protocol.GestSwipe3Up: return ActSwipe3Up;
                case Protocol.GestSwipe3Down: return ActSwipe3Down;
                case Protocol.GestSwipe3Left: return ActSwipe3Left;
                case Protocol.GestSwipe3Right: return ActSwipe3Right;
                case Protocol.GestSwipe4Up: return ActSwipe4Up;
                case Protocol.GestSwipe4Down: return ActSwipe4Down;
                case Protocol.GestSwipe4Left: return ActSwipe4Left;
                case Protocol.GestSwipe4Right: return ActSwipe4Right;
                case Protocol.GestEdgeLeft: return ActEdgeLeft;
                case Protocol.GestEdgeRight: return ActEdgeRight;
                case Protocol.GestEdgeTop: return ActEdgeTop;
                default: return GestureActions.Disabled;
            }
        }

        public void Save(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("CursorSpeed=" + CursorSpeed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine("PointerAcceleration=" + PointerAcceleration);
                sb.AppendLine("ScrollSpeed=" + ScrollSpeed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine("NaturalScroll=" + NaturalScroll);
                sb.AppendLine("ZoomSpeed=" + ZoomSpeed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine("ContinuousAltTab=" + ContinuousAltTab);
                sb.AppendLine("SwapButtons=" + SwapButtons);
                sb.AppendLine("MinimizeToTray=" + MinimizeToTray);
                sb.AppendLine("StartMinimized=" + StartMinimized);
                sb.AppendLine("AutoStartWindows=" + AutoStartWindows);
                sb.AppendLine("ActTap2=" + ActTap2);
                sb.AppendLine("ActTap3=" + ActTap3);
                sb.AppendLine("ActTap4=" + ActTap4);
                sb.AppendLine("ActSwipe3Up=" + ActSwipe3Up);
                sb.AppendLine("ActSwipe3Down=" + ActSwipe3Down);
                sb.AppendLine("ActSwipe3Left=" + ActSwipe3Left);
                sb.AppendLine("ActSwipe3Right=" + ActSwipe3Right);
                sb.AppendLine("ActSwipe4Up=" + ActSwipe4Up);
                sb.AppendLine("ActSwipe4Down=" + ActSwipe4Down);
                sb.AppendLine("ActSwipe4Left=" + ActSwipe4Left);
                sb.AppendLine("ActSwipe4Right=" + ActSwipe4Right);
                sb.AppendLine("ActEdgeLeft=" + ActEdgeLeft);
                sb.AppendLine("ActEdgeRight=" + ActEdgeRight);
                sb.AppendLine("ActEdgeTop=" + ActEdgeTop);
                File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
            }
        }

        public static AppConfig Load(string path)
        {
            AppConfig cfg = new AppConfig();
            try
            {
                if (!File.Exists(path)) return cfg;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    int idx = raw.IndexOf('=');
                    if (idx <= 0) continue;
                    string k = raw.Substring(0, idx).Trim();
                    string v = raw.Substring(idx + 1).Trim();
                    double d;
                    bool b;
                    switch (k)
                    {
                        case "CursorSpeed":
                            if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                                cfg.CursorSpeed = Clamp(d, 0.2, 4.0);
                            break;
                        case "PointerAcceleration":
                            if (bool.TryParse(v, out b)) cfg.PointerAcceleration = b;
                            break;
                        case "ScrollSpeed":
                            if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                                cfg.ScrollSpeed = Clamp(d, 0.2, 4.0);
                            break;
                        case "NaturalScroll":
                            if (bool.TryParse(v, out b)) cfg.NaturalScroll = b;
                            break;
                        case "ZoomSpeed":
                            if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                                cfg.ZoomSpeed = Clamp(d, 0.2, 4.0);
                            break;
                        case "ContinuousAltTab":
                            if (bool.TryParse(v, out b)) cfg.ContinuousAltTab = b;
                            break;
                        case "SwapButtons":
                            if (bool.TryParse(v, out b)) cfg.SwapButtons = b;
                            break;
                        case "MinimizeToTray":
                            if (bool.TryParse(v, out b)) cfg.MinimizeToTray = b;
                            break;
                        case "StartMinimized":
                            if (bool.TryParse(v, out b)) cfg.StartMinimized = b;
                            break;
                        case "AutoStartWindows":
                            if (bool.TryParse(v, out b)) cfg.AutoStartWindows = b;
                            break;
                        case "ActTap2": cfg.ActTap2 = v; break;
                        case "ActTap3": cfg.ActTap3 = v; break;
                        case "ActTap4": cfg.ActTap4 = v; break;
                        case "ActSwipe3Up": cfg.ActSwipe3Up = v; break;
                        case "ActSwipe3Down": cfg.ActSwipe3Down = v; break;
                        case "ActSwipe3Left": cfg.ActSwipe3Left = v; break;
                        case "ActSwipe3Right": cfg.ActSwipe3Right = v; break;
                        case "ActSwipe4Up": cfg.ActSwipe4Up = v; break;
                        case "ActSwipe4Down": cfg.ActSwipe4Down = v; break;
                        case "ActSwipe4Left": cfg.ActSwipe4Left = v; break;
                        case "ActSwipe4Right": cfg.ActSwipe4Right = v; break;
                        case "ActEdgeLeft": cfg.ActEdgeLeft = v; break;
                        case "ActEdgeRight": cfg.ActEdgeRight = v; break;
                        case "ActEdgeTop": cfg.ActEdgeTop = v; break;
                    }
                }
            }
            catch
            {
            }
            return cfg;
        }

        private static double Clamp(double val, double min, double max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }
    }

    sealed class InputInjector
    {
        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;

        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_XDOWN = 0x0080;
        private const uint MOUSEEVENTF_XUP = 0x0100;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;
        private const uint MOUSEEVENTF_HWHEEL = 0x1000;

        private const uint XBUTTON1 = 0x0001;
        private const uint XBUTTON2 = 0x0002;

        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const ushort VK_BACK = 0x08;
        private const ushort VK_TAB = 0x09;
        private const ushort VK_RETURN = 0x0D;
        private const ushort VK_SHIFT = 0x10;
        private const ushort VK_CONTROL = 0x11;
        private const ushort VK_MENU = 0x12;
        private const ushort VK_ESCAPE = 0x1B;
        private const ushort VK_LEFT = 0x25;
        private const ushort VK_UP = 0x26;
        private const ushort VK_RIGHT = 0x27;
        private const ushort VK_DOWN = 0x28;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_LSHIFT = 0xA0;
        private const ushort VK_LCONTROL = 0xA2;
        private const ushort VK_LMENU = 0xA4;
        private const ushort VK_VOLUME_MUTE = 0xAD;
        private const ushort VK_VOLUME_DOWN = 0xAE;
        private const ushort VK_VOLUME_UP = 0xAF;
        private const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
        private const ushort VK_MEDIA_PREV_TRACK = 0xB1;
        private const ushort VK_MEDIA_STOP = 0xB2;
        private const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;
        private const ushort VK_OEM_PERIOD = 0xBE;

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public InputUnion u;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
            [FieldOffset(0)]
            public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        private static extern bool LockWorkStation();

        private readonly AppConfig _config;
        private double _fracX;
        private double _fracY;
        private double _scrollFracX;
        private double _scrollFracY;
        private double _zoomFrac;
        private bool _altTabActive;
        private bool _leftButtonDown;
        private bool _paused;
        private readonly bool _dryRun;
        private readonly List<string> _dryRunLog;

        public Action<string> OnLog;

        public bool Paused
        {
            get { return _paused; }
            set
            {
                _paused = value;
                if (_paused) ReleaseHeldStates();
            }
        }

        public bool AltTabActive { get { return _altTabActive; } }
        public List<string> DryRunLog { get { return _dryRunLog; } }

        public InputInjector(AppConfig config, bool dryRun)
        {
            _config = config;
            _dryRun = dryRun;
            _dryRunLog = dryRun ? new List<string>() : null;
        }

        public static int InputStructSize
        {
            get { return Marshal.SizeOf(typeof(INPUT)); }
        }

        public void ComputeMoveDelta(int rawQuarterPxX, int rawQuarterPxY, out int outDx, out int outDy)
        {
            double dx = rawQuarterPxX / 4.0;
            double dy = rawQuarterPxY / 4.0;
            double speed = Math.Sqrt(dx * dx + dy * dy);
            double gain = _config.CursorSpeed;

            if (_config.PointerAcceleration && speed > 0.001)
            {
                // Smooth Windows Precision-inspired acceleration curve
                double accel;
                if (speed < 2.0)
                    accel = 0.72 + (speed / 2.0) * 0.28;
                else if (speed < 12.0)
                    accel = 1.0 + ((speed - 2.0) / 10.0) * 0.85;
                else
                    accel = Math.Min(3.2, 1.85 + ((speed - 12.0) / 28.0) * 1.35);
                gain *= accel;
            }

            _fracX += dx * gain;
            _fracY += dy * gain;

            outDx = (int)Math.Truncate(_fracX);
            outDy = (int)Math.Truncate(_fracY);
            _fracX -= outDx;
            _fracY -= outDy;
        }

        public void Move(int rawQuarterPxX, int rawQuarterPxY)
        {
            if (_paused) return;
            int dx, dy;
            ComputeMoveDelta(rawQuarterPxX, rawQuarterPxY, out dx, out dy);
            if (dx == 0 && dy == 0) return;

            if (_dryRun)
            {
                _dryRunLog.Add("MOVE:" + dx + "," + dy);
                return;
            }

            INPUT[] inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].u.mi.dx = dx;
            inputs[0].u.mi.dy = dy;
            inputs[0].u.mi.dwFlags = MOUSEEVENTF_MOVE;
            SendInput(1, inputs, InputStructSize);
        }

        public void Button(byte button, byte action)
        {
            if (_paused) return;
            if (_config.SwapButtons)
            {
                if (button == Protocol.BtnLeft) button = Protocol.BtnRight;
                else if (button == Protocol.BtnRight) button = Protocol.BtnLeft;
            }

            if (button == Protocol.BtnLeft)
            {
                if (action == Protocol.BtnDown) _leftButtonDown = true;
                else if (action == Protocol.BtnUp) _leftButtonDown = false;
            }

            if (_dryRun)
            {
                _dryRunLog.Add("BTN:" + button + ":" + action);
                return;
            }

            if (action == Protocol.BtnDoubleClick)
            {
                SendMouseButton(button, true);
                SendMouseButton(button, false);
                Thread.Sleep(25);
                SendMouseButton(button, true);
                SendMouseButton(button, false);
            }
            else if (action == Protocol.BtnClick)
            {
                SendMouseButton(button, true);
                SendMouseButton(button, false);
            }
            else if (action == Protocol.BtnDown)
            {
                SendMouseButton(button, true);
            }
            else if (action == Protocol.BtnUp)
            {
                SendMouseButton(button, false);
            }
        }

        public void Scroll(int dx, int dy)
        {
            if (_paused) return;
            double mult = _config.ScrollSpeed;
            double sx = dx * mult;
            double sy = dy * mult;
            if (_config.NaturalScroll)
            {
                // Natural scrolling moves content in finger direction
                // Android sends finger movement delta (+dy = finger down = scroll up/wheel positive)
                // Classic scroll flips it
            }
            else
            {
                sx = -sx;
                sy = -sy;
            }

            _scrollFracX += sx;
            _scrollFracY += sy;
            int outX = (int)Math.Truncate(_scrollFracX);
            int outY = (int)Math.Truncate(_scrollFracY);
            _scrollFracX -= outX;
            _scrollFracY -= outY;

            if (outX == 0 && outY == 0) return;
            if (_dryRun)
            {
                _dryRunLog.Add("SCROLL:" + outX + "," + outY);
                return;
            }

            List<INPUT> list = new List<INPUT>(2);
            if (outY != 0)
            {
                INPUT inp = new INPUT();
                inp.type = INPUT_MOUSE;
                inp.u.mi.mouseData = unchecked((uint)outY);
                inp.u.mi.dwFlags = MOUSEEVENTF_WHEEL;
                list.Add(inp);
            }
            if (outX != 0)
            {
                INPUT inp = new INPUT();
                inp.type = INPUT_MOUSE;
                inp.u.mi.mouseData = unchecked((uint)(-outX));
                inp.u.mi.dwFlags = MOUSEEVENTF_HWHEEL;
                list.Add(inp);
            }
            SendInput((uint)list.Count, list.ToArray(), InputStructSize);
        }

        public void Zoom(int delta, bool end)
        {
            if (_paused) return;
            _zoomFrac += delta * _config.ZoomSpeed;
            int outDelta = (int)Math.Truncate(_zoomFrac);
            _zoomFrac -= outDelta;
            if (end) _zoomFrac = 0;
            if (outDelta == 0) return;

            if (_dryRun)
            {
                _dryRunLog.Add("ZOOM:" + outDelta);
                return;
            }

            List<INPUT> list = new List<INPUT>(3);
            list.Add(MakeKey(VK_LCONTROL, false));
            INPUT wheel = new INPUT();
            wheel.type = INPUT_MOUSE;
            wheel.u.mi.mouseData = unchecked((uint)outDelta);
            wheel.u.mi.dwFlags = MOUSEEVENTF_WHEEL;
            list.Add(wheel);
            list.Add(MakeKey(VK_LCONTROL, true));
            SendInput((uint)list.Count, list.ToArray(), InputStructSize);
        }

        public void HandleGesture(byte gestureId, byte phase, int param)
        {
            if (_paused) return;

            // Continuous 3-finger Alt+Tab app switcher
            if (_config.ContinuousAltTab &&
                (gestureId == Protocol.GestSwipe3Left || gestureId == Protocol.GestSwipe3Right))
            {
                if (phase == Protocol.PhaseBegin)
                {
                    BeginAltTab(gestureId == Protocol.GestSwipe3Right);
                    return;
                }
                if (phase == Protocol.PhaseUpdate)
                {
                    StepAltTab(param);
                    return;
                }
                if (phase == Protocol.PhaseEnd)
                {
                    EndAltTab();
                    return;
                }
            }

            if (phase == Protocol.PhaseEnd && _altTabActive)
            {
                EndAltTab();
                return;
            }

            string action = _config.GetGestureAction(gestureId);
            if (action == GestureActions.Disabled) return;
            Log("Gesture -> " + action);
            ExecuteAction(action);
        }

        private void BeginAltTab(bool forward)
        {
            if (_dryRun)
            {
                _altTabActive = true;
                _dryRunLog.Add("ALTTAB:BEGIN:" + (forward ? "R" : "L"));
                return;
            }
            if (!_altTabActive)
            {
                _altTabActive = true;
                List<INPUT> list = new List<INPUT>(4);
                list.Add(MakeKey(VK_LMENU, false));
                if (!forward) list.Add(MakeKey(VK_LSHIFT, false));
                list.Add(MakeKey(VK_TAB, false));
                list.Add(MakeKey(VK_TAB, true));
                if (!forward) list.Add(MakeKey(VK_LSHIFT, true));
                SendInput((uint)list.Count, list.ToArray(), InputStructSize);
                Log("Gesture -> Alt+Tab Switcher (live)");
            }
        }

        private void StepAltTab(int steps)
        {
            if (!_altTabActive || steps == 0) return;
            if (_dryRun)
            {
                _dryRunLog.Add("ALTTAB:STEP:" + steps);
                return;
            }
            bool forward = steps > 0;
            int count = Math.Min(Math.Abs(steps), 5);
            for (int i = 0; i < count; i++)
            {
                List<INPUT> list = new List<INPUT>(4);
                if (!forward) list.Add(MakeKey(VK_LSHIFT, false));
                list.Add(MakeKey(VK_TAB, false));
                list.Add(MakeKey(VK_TAB, true));
                if (!forward) list.Add(MakeKey(VK_LSHIFT, true));
                SendInput((uint)list.Count, list.ToArray(), InputStructSize);
            }
        }

        private void EndAltTab()
        {
            if (!_altTabActive) return;
            _altTabActive = false;
            if (_dryRun)
            {
                _dryRunLog.Add("ALTTAB:END");
                return;
            }
            INPUT[] inp = new INPUT[1] { MakeKey(VK_LMENU, true) };
            SendInput(1, inp, InputStructSize);
        }

        public void ReleaseHeldStates()
        {
            if (_altTabActive)
            {
                EndAltTab();
            }
            if (_leftButtonDown)
            {
                _leftButtonDown = false;
                if (!_dryRun) SendMouseButton(Protocol.BtnLeft, false);
            }
        }

        public void ExecuteAction(string action)
        {
            if (_dryRun)
            {
                _dryRunLog.Add("ACT:" + action);
                return;
            }

            switch (action)
            {
                case GestureActions.LeftClick: Button(Protocol.BtnLeft, Protocol.BtnClick); break;
                case GestureActions.RightClick: Button(Protocol.BtnRight, Protocol.BtnClick); break;
                case GestureActions.MiddleClick: Button(Protocol.BtnMiddle, Protocol.BtnClick); break;
                case GestureActions.BrowserBack: SendKeyCombo(VK_LEFT, false, false, true, false); break;
                case GestureActions.BrowserForward: SendKeyCombo(VK_RIGHT, false, false, true, false); break;
                case GestureActions.Search: SendKeyCombo((ushort)'S', false, false, false, true); break;
                case GestureActions.QuickSettings: SendKeyCombo((ushort)'A', false, false, false, true); break;
                case GestureActions.Notifications: SendKeyCombo((ushort)'N', false, false, false, true); break;
                case GestureActions.Widgets: SendKeyCombo((ushort)'W', false, false, false, true); break;
                case GestureActions.TaskView: SendKeyCombo(VK_TAB, false, false, false, true); break;
                case GestureActions.ShowDesktop: SendKeyCombo((ushort)'D', false, false, false, true); break;
                case GestureActions.AltTabSwitcher: SendKeyCombo(VK_TAB, false, false, true, false); break;
                case GestureActions.AltTabPrev: SendKeyCombo(VK_TAB, false, true, true, false); break;
                case GestureActions.DesktopNext: SendKeyCombo(VK_RIGHT, true, false, false, true); break;
                case GestureActions.DesktopPrev: SendKeyCombo(VK_LEFT, true, false, false, true); break;
                case GestureActions.MaximizeWindow: SendKeyCombo(VK_UP, false, false, false, true); break;
                case GestureActions.MinimizeWindow: SendKeyCombo(VK_DOWN, false, false, false, true); break;
                case GestureActions.SnapLeft: SendKeyCombo(VK_LEFT, false, false, false, true); break;
                case GestureActions.SnapRight: SendKeyCombo(VK_RIGHT, false, false, false, true); break;
                case GestureActions.CloseTab: SendKeyCombo((ushort)'W', true, false, false, false); break;
                case GestureActions.NewTab: SendKeyCombo((ushort)'T', true, false, false, false); break;
                case GestureActions.Copy: SendKeyCombo((ushort)'C', true, false, false, false); break;
                case GestureActions.Paste: SendKeyCombo((ushort)'V', true, false, false, false); break;
                case GestureActions.Undo: SendKeyCombo((ushort)'Z', true, false, false, false); break;
                case GestureActions.PlayPause: TapKey(VK_MEDIA_PLAY_PAUSE); break;
                case GestureActions.Mute: TapKey(VK_VOLUME_MUTE); break;
                case GestureActions.Screenshot: SendKeyCombo((ushort)'S', false, true, false, true); break;
                case GestureActions.LockPc:
                    try { LockWorkStation(); } catch { }
                    break;
            }
        }

        public void SendKeyPacket(ushort vk, byte mods, byte action)
        {
            if (_paused) return;
            bool ctrl = (mods & 0x01) != 0;
            bool shift = (mods & 0x02) != 0;
            bool alt = (mods & 0x04) != 0;
            bool win = (mods & 0x08) != 0;

            if (_dryRun)
            {
                _dryRunLog.Add("KEY:" + vk + ":" + mods + ":" + action);
                return;
            }

            if (action == 2)
            {
                SendKeyCombo(vk, ctrl, shift, alt, win);
            }
            else if (action == 1)
            {
                INPUT[] inp = new INPUT[1] { MakeKey(vk, false) };
                SendInput(1, inp, InputStructSize);
            }
            else if (action == 0)
            {
                INPUT[] inp = new INPUT[1] { MakeKey(vk, true) };
                SendInput(1, inp, InputStructSize);
            }
        }

        public void SendUnicodeText(string text)
        {
            if (_paused || string.IsNullOrEmpty(text)) return;
            if (_dryRun)
            {
                _dryRunLog.Add("TEXT:" + text);
                return;
            }

            List<INPUT> list = new List<INPUT>(text.Length * 2);
            foreach (char ch in text)
            {
                if (ch == '\n')
                {
                    list.Add(MakeKey(VK_RETURN, false));
                    list.Add(MakeKey(VK_RETURN, true));
                    continue;
                }
                if (ch == '\r') continue;

                INPUT down = new INPUT();
                down.type = INPUT_KEYBOARD;
                down.u.ki.wVk = 0;
                down.u.ki.wScan = ch;
                down.u.ki.dwFlags = KEYEVENTF_UNICODE;
                list.Add(down);

                INPUT up = new INPUT();
                up.type = INPUT_KEYBOARD;
                up.u.ki.wVk = 0;
                up.u.ki.wScan = ch;
                up.u.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
                list.Add(up);
            }
            if (list.Count > 0)
            {
                SendInput((uint)list.Count, list.ToArray(), InputStructSize);
            }
        }

        public void SendMedia(byte cmd)
        {
            if (_paused) return;
            if (_dryRun)
            {
                _dryRunLog.Add("MEDIA:" + cmd);
                return;
            }
            switch (cmd)
            {
                case Protocol.MediaPlayPause: TapKey(VK_MEDIA_PLAY_PAUSE); break;
                case Protocol.MediaNext: TapKey(VK_MEDIA_NEXT_TRACK); break;
                case Protocol.MediaPrev: TapKey(VK_MEDIA_PREV_TRACK); break;
                case Protocol.MediaStop: TapKey(VK_MEDIA_STOP); break;
                case Protocol.MediaVolUp: TapKey(VK_VOLUME_UP); break;
                case Protocol.MediaVolDown: TapKey(VK_VOLUME_DOWN); break;
                case Protocol.MediaMute: TapKey(VK_VOLUME_MUTE); break;
                case Protocol.MediaScreenshot: SendKeyCombo((ushort)'S', false, true, false, true); break;
                case Protocol.MediaLock:
                    try { LockWorkStation(); } catch { }
                    break;
                case Protocol.MediaTaskView: SendKeyCombo(VK_TAB, false, false, false, true); break;
                case Protocol.MediaDesktop: SendKeyCombo((ushort)'D', false, false, false, true); break;
                case Protocol.MediaEmoji: SendKeyCombo(VK_OEM_PERIOD, false, false, false, true); break;
                case Protocol.MediaEscape: TapKey(VK_ESCAPE); break;
                case Protocol.MediaEnter: TapKey(VK_RETURN); break;
                case Protocol.MediaBackspace: TapKey(VK_BACK); break;
            }
        }

        private void SendMouseButton(byte button, bool down)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_MOUSE;
            switch (button)
            {
                case Protocol.BtnLeft:
                    inp.u.mi.dwFlags = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP;
                    break;
                case Protocol.BtnRight:
                    inp.u.mi.dwFlags = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP;
                    break;
                case Protocol.BtnMiddle:
                    inp.u.mi.dwFlags = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP;
                    break;
                case Protocol.BtnBack:
                    inp.u.mi.dwFlags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                    inp.u.mi.mouseData = XBUTTON1;
                    break;
                case Protocol.BtnForward:
                    inp.u.mi.dwFlags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                    inp.u.mi.mouseData = XBUTTON2;
                    break;
                default:
                    return;
            }
            SendInput(1, new INPUT[] { inp }, InputStructSize);
        }

        private void TapKey(ushort vk)
        {
            INPUT[] inputs = new INPUT[2];
            inputs[0] = MakeKey(vk, false);
            inputs[1] = MakeKey(vk, true);
            SendInput(2, inputs, InputStructSize);
        }

        private void SendKeyCombo(ushort vk, bool ctrl, bool shift, bool alt, bool win)
        {
            List<INPUT> list = new List<INPUT>(10);
            if (win) list.Add(MakeKey(VK_LWIN, false));
            if (ctrl) list.Add(MakeKey(VK_LCONTROL, false));
            if (alt) list.Add(MakeKey(VK_LMENU, false));
            if (shift) list.Add(MakeKey(VK_LSHIFT, false));

            list.Add(MakeKey(vk, false));
            list.Add(MakeKey(vk, true));

            if (shift) list.Add(MakeKey(VK_LSHIFT, true));
            if (alt) list.Add(MakeKey(VK_LMENU, true));
            if (ctrl) list.Add(MakeKey(VK_LCONTROL, true));
            if (win) list.Add(MakeKey(VK_LWIN, true));

            SendInput((uint)list.Count, list.ToArray(), InputStructSize);
        }

        private static bool IsExtendedKey(ushort vk)
        {
            return vk == VK_LEFT || vk == VK_UP || vk == VK_RIGHT || vk == VK_DOWN ||
                   vk == VK_LWIN || vk == 0x5C || vk == 0x2D || vk == 0x2E ||
                   vk == 0x24 || vk == 0x23 || vk == 0x21 || vk == 0x22 ||
                   vk == VK_VOLUME_MUTE || vk == VK_VOLUME_DOWN || vk == VK_VOLUME_UP ||
                   vk == VK_MEDIA_NEXT_TRACK || vk == VK_MEDIA_PREV_TRACK ||
                   vk == VK_MEDIA_STOP || vk == VK_MEDIA_PLAY_PAUSE;
        }

        private static INPUT MakeKey(ushort vk, bool keyUp)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.u.ki.wVk = vk;
            inp.u.ki.wScan = (ushort)MapVirtualKey(vk, 0);
            uint flags = 0;
            if (IsExtendedKey(vk)) flags |= KEYEVENTF_EXTENDEDKEY;
            if (keyUp) flags |= KEYEVENTF_KEYUP;
            inp.u.ki.dwFlags = flags;
            return inp;
        }

        private void Log(string msg)
        {
            Action<string> cb = OnLog;
            if (cb != null) cb(msg);
        }
    }

    sealed class BluetoothRfcommServer
    {
        private const ushort AF_BTH = 32;
        private const int SOCK_STREAM = 1;
        private const int BTHPROTO_RFCOMM = 3;
        private const uint BT_PORT_ANY = 0xFFFFFFFF;
        private const uint NS_BTH = 16;
        private const int RNRSERVICE_REGISTER = 0;
        private const int RNRSERVICE_DELETE = 2;
        private static readonly IntPtr INVALID_SOCKET = new IntPtr(-1);
        private const int SOCKET_ERROR = -1;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct SOCKADDR_BTH
        {
            public ushort addressFamily;
            public ulong btAddr;
            public Guid serviceClassId;
            public uint port;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SOCKET_ADDRESS
        {
            public IntPtr lpSockaddr;
            public int iSockaddrLength;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CSADDR_INFO
        {
            public SOCKET_ADDRESS LocalAddr;
            public SOCKET_ADDRESS RemoteAddr;
            public int iSocketType;
            public int iProtocol;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WSAQUERYSETW
        {
            public uint dwSize;
            public string lpszServiceInstanceName;
            public IntPtr lpServiceClassId;
            public IntPtr lpVersion;
            public string lpszComment;
            public uint dwNameSpace;
            public IntPtr lpNSProviderId;
            public string lpszContext;
            public uint dwNumberOfProtocols;
            public IntPtr lpafpProtocols;
            public string lpszQueryString;
            public uint dwNumberOfCsAddrs;
            public IntPtr lpcsaBuffer;
            public uint dwOutputFlags;
            public IntPtr lpBlob;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WSAData
        {
            public ushort wVersion;
            public ushort wHighVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 257)]
            public string szDescription;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 129)]
            public string szSystemStatus;
            public ushort iMaxSockets;
            public ushort iMaxUdpDg;
            public IntPtr lpVendorInfo;
        }

        [DllImport("ws2_32.dll", CharSet = CharSet.Ansi)]
        private static extern int WSAStartup(ushort wVersionRequested, out WSAData lpWSAData);

        [DllImport("ws2_32.dll")]
        private static extern int WSACleanup();

        [DllImport("ws2_32.dll")]
        private static extern int WSAGetLastError();

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern IntPtr socket(int af, int type, int protocol);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int bind(IntPtr s, ref SOCKADDR_BTH name, int namelen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int getsockname(IntPtr s, ref SOCKADDR_BTH name, ref int namelen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int listen(IntPtr s, int backlog);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern IntPtr accept(IntPtr s, ref SOCKADDR_BTH addr, ref int addrlen);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int recv(IntPtr s, byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int send(IntPtr s, byte[] buf, int len, int flags);

        [DllImport("ws2_32.dll", SetLastError = true)]
        private static extern int closesocket(IntPtr s);

        [DllImport("ws2_32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int WSASetServiceW(ref WSAQUERYSETW lpqsRegInfo, int essOperation, uint dwControlFlags);

        public static int SockAddrBthSize
        {
            get { return Marshal.SizeOf(typeof(SOCKADDR_BTH)); }
        }

        private readonly InputInjector _injector;
        private Thread _thread;
        private volatile bool _running;
        private IntPtr _listenSocket = INVALID_SOCKET;
        private IntPtr _clientSocket = INVALID_SOCKET;
        private bool _wsaStarted;
        private bool _sdpRegistered;
        private SOCKADDR_BTH _boundAddr;

        private IntPtr _memSockAddr = IntPtr.Zero;
        private IntPtr _memGuid = IntPtr.Zero;
        private IntPtr _memCsAddr = IntPtr.Zero;
        private WSAQUERYSETW _querySet;

        public Action<string, bool> OnStatusChanged;
        public Action<string> OnClientConnected;
        public Action OnClientDisconnected;
        public Action<string> OnLog;
        public Action<long> OnStats;

        private long _packetCount;

        public bool IsRunning { get { return _running; } }
        public int RfcommChannel { get { return (int)_boundAddr.port; } }

        public BluetoothRfcommServer(InputInjector injector)
        {
            _injector = injector;
        }

        public void Start()
        {
            if (_running) return;
            _running = true;
            _thread = new Thread(ServerLoop);
            _thread.IsBackground = true;
            _thread.Name = "BtRfcommServer";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            CloseSocket(ref _clientSocket);
            CloseSocket(ref _listenSocket);
            UnregisterSdp();
            if (_thread != null && _thread.IsAlive)
            {
                _thread.Join(800);
            }
            if (_wsaStarted)
            {
                try { WSACleanup(); } catch { }
                _wsaStarted = false;
            }
            RaiseStatus("Stopped", false);
        }

        private void ServerLoop()
        {
            try
            {
                WSAData data;
                int wsaRes = WSAStartup(0x0202, out data);
                if (wsaRes != 0)
                {
                    RaiseStatus("WSAStartup failed (" + wsaRes + ")", false);
                    _running = false;
                    return;
                }
                _wsaStarted = true;

                _listenSocket = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
                if (_listenSocket == INVALID_SOCKET)
                {
                    int err = WSAGetLastError();
                    RaiseStatus("Bluetooth unavailable (error " + err + "). Turn on Bluetooth and Retry.", false);
                    Log("Failed to open AF_BTH socket. Error=" + err);
                    _running = false;
                    return;
                }

                SOCKADDR_BTH addr = new SOCKADDR_BTH();
                addr.addressFamily = AF_BTH;
                addr.btAddr = 0;
                addr.serviceClassId = Guid.Empty;
                addr.port = BT_PORT_ANY;

                int addrSize = Marshal.SizeOf(typeof(SOCKADDR_BTH));
                if (bind(_listenSocket, ref addr, addrSize) == SOCKET_ERROR)
                {
                    int err = WSAGetLastError();
                    RaiseStatus("Bluetooth bind failed (error " + err + ")", false);
                    Log("bind() failed. Error=" + err);
                    CloseSocket(ref _listenSocket);
                    _running = false;
                    return;
                }

                _boundAddr = new SOCKADDR_BTH();
                int nameLen = addrSize;
                if (getsockname(_listenSocket, ref _boundAddr, ref nameLen) == SOCKET_ERROR)
                {
                    int err = WSAGetLastError();
                    RaiseStatus("getsockname failed (error " + err + ")", false);
                    CloseSocket(ref _listenSocket);
                    _running = false;
                    return;
                }

                if (!RegisterSdp(_boundAddr))
                {
                    int err = WSAGetLastError();
                    Log("SDP registration returned error=" + err + " (channel " + _boundAddr.port + ")");
                    RaiseStatus("Listening (ch " + _boundAddr.port + "), SDP warn " + err, true);
                }

                if (listen(_listenSocket, 2) == SOCKET_ERROR)
                {
                    int err = WSAGetLastError();
                    RaiseStatus("listen() failed (error " + err + ")", false);
                    UnregisterSdp();
                    CloseSocket(ref _listenSocket);
                    _running = false;
                    return;
                }

                RaiseStatus("Waiting for phone on Bluetooth (ch " + _boundAddr.port + ")", true);
                Log("RFCOMM listening on channel " + _boundAddr.port + " | UUID " + Protocol.ServiceUuid);

                while (_running)
                {
                    SOCKADDR_BTH remote = new SOCKADDR_BTH();
                    int remoteLen = addrSize;
                    IntPtr client = accept(_listenSocket, ref remote, ref remoteLen);
                    if (client == INVALID_SOCKET)
                    {
                        if (!_running) break;
                        Thread.Sleep(250);
                        continue;
                    }

                    _clientSocket = client;
                    string remoteName = FormatBtAddress(remote.btAddr);
                    Log("Connected: " + remoteName);
                    RaiseClientConnected(remoteName);

                    HandleClient(client, remoteName);

                    _injector.ReleaseHeldStates();
                    CloseSocket(ref _clientSocket);
                    RaiseClientDisconnected();
                    if (_running)
                    {
                        RaiseStatus("Waiting for phone on Bluetooth (ch " + _boundAddr.port + ")", true);
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Server error: " + ex.Message);
                RaiseStatus("Error: " + ex.Message, false);
            }
            finally
            {
                UnregisterSdp();
                CloseSocket(ref _clientSocket);
                CloseSocket(ref _listenSocket);
                _running = false;
            }
        }

        private void HandleClient(IntPtr client, string fallbackName)
        {
            PacketCodec codec = new PacketCodec();
            byte[] buf = new byte[1024];
            Stopwatch lastStats = Stopwatch.StartNew();

            try
            {
                while (_running)
                {
                    int n = recv(client, buf, buf.Length, 0);
                    if (n <= 0)
                    {
                        break;
                    }
                    List<PacketFrame> frames = codec.Feed(buf, n);
                    for (int i = 0; i < frames.Count; i++)
                    {
                        PacketFrame f = frames[i];
                        _packetCount++;
                        if (!DispatchFrame(client, f, fallbackName))
                        {
                            return;
                        }
                    }

                    if (lastStats.ElapsedMilliseconds >= 250)
                    {
                        lastStats.Restart();
                        Action<long> cb = OnStats;
                        if (cb != null) cb(_packetCount);
                    }
                }
            }
            catch (Exception ex)
            {
                Log("Client loop ended: " + ex.Message);
            }
        }

        private bool DispatchFrame(IntPtr client, PacketFrame f, string fallbackName)
        {
            byte[] p = f.Payload;
            switch (f.Type)
            {
                case Protocol.MsgHello:
                    {
                        string devName = fallbackName;
                        if (p.Length > 2)
                        {
                            devName = Encoding.UTF8.GetString(p, 2, p.Length - 2).Trim();
                            if (string.IsNullOrEmpty(devName)) devName = fallbackName;
                        }
                        Log("Phone ready: " + devName);
                        RaiseClientConnected(devName);
                        byte[] ack = new byte[] { Protocol.Version, 0, 0x01 };
                        SendFrame(client, Protocol.MsgAck, ack);
                        break;
                    }
                case Protocol.MsgPing:
                    {
                        SendFrame(client, Protocol.MsgPong, p);
                        break;
                    }
                case Protocol.MsgMove:
                    {
                        if (p.Length >= 4)
                        {
                            short dx = BitConverter.ToInt16(p, 0);
                            short dy = BitConverter.ToInt16(p, 2);
                            _injector.Move(dx, dy);
                        }
                        break;
                    }
                case Protocol.MsgButton:
                    {
                        if (p.Length >= 2)
                        {
                            _injector.Button(p[0], p[1]);
                        }
                        break;
                    }
                case Protocol.MsgScroll:
                    {
                        if (p.Length >= 4)
                        {
                            short dx = BitConverter.ToInt16(p, 0);
                            short dy = BitConverter.ToInt16(p, 2);
                            _injector.Scroll(dx, dy);
                        }
                        break;
                    }
                case Protocol.MsgZoom:
                    {
                        if (p.Length >= 2)
                        {
                            short delta = BitConverter.ToInt16(p, 0);
                            bool end = p.Length >= 3 && (p[2] & 0x01) != 0;
                            _injector.Zoom(delta, end);
                        }
                        break;
                    }
                case Protocol.MsgGesture:
                    {
                        if (p.Length >= 2)
                        {
                            byte gest = p[0];
                            byte phase = p[1];
                            short param = p.Length >= 4 ? BitConverter.ToInt16(p, 2) : (short)0;
                            _injector.HandleGesture(gest, phase, param);
                        }
                        break;
                    }
                case Protocol.MsgKey:
                    {
                        if (p.Length >= 4)
                        {
                            ushort vk = BitConverter.ToUInt16(p, 0);
                            byte mods = p[2];
                            byte act = p[3];
                            _injector.SendKeyPacket(vk, mods, act);
                        }
                        break;
                    }
                case Protocol.MsgText:
                    {
                        if (p.Length > 0)
                        {
                            string text = Encoding.UTF8.GetString(p);
                            _injector.SendUnicodeText(text);
                        }
                        break;
                    }
                case Protocol.MsgMedia:
                    {
                        if (p.Length >= 1)
                        {
                            _injector.SendMedia(p[0]);
                        }
                        break;
                    }
                case Protocol.MsgDisconnect:
                    Log("Phone disconnected cleanly.");
                    return false;
            }
            return true;
        }

        private void SendFrame(IntPtr client, byte type, byte[] payload)
        {
            byte[] encoded = PacketCodec.Encode(type, payload);
            try
            {
                send(client, encoded, encoded.Length, 0);
            }
            catch
            {
            }
        }

        private bool RegisterSdp(SOCKADDR_BTH bound)
        {
            UnregisterSdp();
            int saSize = Marshal.SizeOf(typeof(SOCKADDR_BTH));
            _memSockAddr = Marshal.AllocHGlobal(saSize);
            Marshal.StructureToPtr(bound, _memSockAddr, false);

            _memGuid = Marshal.AllocHGlobal(16);
            byte[] gbytes = Protocol.ServiceUuid.ToByteArray();
            Marshal.Copy(gbytes, 0, _memGuid, 16);

            CSADDR_INFO cs = new CSADDR_INFO();
            cs.LocalAddr.lpSockaddr = _memSockAddr;
            cs.LocalAddr.iSockaddrLength = saSize;
            cs.RemoteAddr.lpSockaddr = _memSockAddr;
            cs.RemoteAddr.iSockaddrLength = saSize;
            cs.iSocketType = SOCK_STREAM;
            cs.iProtocol = BTHPROTO_RFCOMM;

            _memCsAddr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(CSADDR_INFO)));
            Marshal.StructureToPtr(cs, _memCsAddr, false);

            _querySet = new WSAQUERYSETW();
            _querySet.dwSize = (uint)Marshal.SizeOf(typeof(WSAQUERYSETW));
            _querySet.lpszServiceInstanceName = "Precision Trackpad Receiver";
            _querySet.lpServiceClassId = _memGuid;
            _querySet.lpszComment = "Windows Precision Touchpad over Bluetooth RFCOMM";
            _querySet.dwNameSpace = NS_BTH;
            _querySet.dwNumberOfCsAddrs = 1;
            _querySet.lpcsaBuffer = _memCsAddr;

            int res = WSASetServiceW(ref _querySet, RNRSERVICE_REGISTER, 0);
            if (res == 0)
            {
                _sdpRegistered = true;
                return true;
            }
            return false;
        }

        private void UnregisterSdp()
        {
            if (_sdpRegistered)
            {
                try { WSASetServiceW(ref _querySet, RNRSERVICE_DELETE, 0); } catch { }
                _sdpRegistered = false;
            }
            if (_memCsAddr != IntPtr.Zero) { Marshal.FreeHGlobal(_memCsAddr); _memCsAddr = IntPtr.Zero; }
            if (_memGuid != IntPtr.Zero) { Marshal.FreeHGlobal(_memGuid); _memGuid = IntPtr.Zero; }
            if (_memSockAddr != IntPtr.Zero) { Marshal.FreeHGlobal(_memSockAddr); _memSockAddr = IntPtr.Zero; }
        }

        private static void CloseSocket(ref IntPtr s)
        {
            if (s != INVALID_SOCKET && s != IntPtr.Zero)
            {
                try { closesocket(s); } catch { }
                s = INVALID_SOCKET;
            }
        }

        private static string FormatBtAddress(ulong addr)
        {
            if (addr == 0) return "Android Phone";
            return string.Format("{0:X2}:{1:X2}:{2:X2}:{3:X2}:{4:X2}:{5:X2}",
                (addr >> 40) & 0xFF, (addr >> 32) & 0xFF, (addr >> 24) & 0xFF,
                (addr >> 16) & 0xFF, (addr >> 8) & 0xFF, addr & 0xFF);
        }

        private void RaiseStatus(string text, bool active)
        {
            Action<string, bool> cb = OnStatusChanged;
            if (cb != null) cb(text, active);
        }

        private void RaiseClientConnected(string name)
        {
            Action<string> cb = OnClientConnected;
            if (cb != null) cb(name);
        }

        private void RaiseClientDisconnected()
        {
            Action cb = OnClientDisconnected;
            if (cb != null) cb();
        }

        private void Log(string msg)
        {
            Action<string> cb = OnLog;
            if (cb != null) cb(msg);
        }
    }

    static class AppleGraphics
    {
        public static GraphicsPath RoundedRect(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0)
            {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon CreateTrackpadIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath bg = RoundedRect(new Rectangle(2, 2, 27, 27), 7))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(28, 28, 30)))
                using (Pen border = new Pen(Color.FromArgb(72, 72, 74), 1.2f))
                {
                    g.FillPath(br, bg);
                    g.DrawPath(border, bg);
                }
                using (GraphicsPath pad = RoundedRect(new Rectangle(7, 8, 17, 15), 3))
                using (Pen accent = new Pen(Color.FromArgb(10, 132, 255), 1.6f))
                {
                    g.DrawPath(accent, pad);
                }
                using (Pen line = new Pen(Color.FromArgb(142, 142, 147), 1f))
                {
                    g.DrawLine(line, 8, 19, 23, 19);
                }
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(10, 132, 255)))
                {
                    g.FillEllipse(dot, 14, 12, 4, 4);
                }
                IntPtr hIcon = bmp.GetHicon();
                Icon icon = (Icon)Icon.FromHandle(hIcon).Clone();
                DestroyIcon(hIcon);
                return icon;
            }
        }
    }

    sealed class AppleCard : Panel
    {
        public Color FillColor = Color.FromArgb(28, 28, 30);
        public Color BorderColor = Color.FromArgb(52, 52, 56);
        public int CornerRadius = 14;

        public AppleCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = AppleGraphics.RoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(FillColor))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(br, path);
                e.Graphics.DrawPath(pen, path);
            }
        }
    }

    sealed class AppleButton : Button
    {
        public Color NormalColor = Color.FromArgb(44, 44, 46);
        public Color HoverColor = Color.FromArgb(58, 58, 62);
        public Color PressedColor = Color.FromArgb(72, 72, 76);
        public Color BorderColor = Color.FromArgb(64, 64, 68);
        public int CornerRadius = 10;
        private bool _hover;
        private bool _down;

        public AppleButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Color.FromArgb(245, 245, 247);
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color c = _down ? PressedColor : (_hover ? HoverColor : NormalColor);
            using (GraphicsPath path = AppleGraphics.RoundedRect(rect, CornerRadius))
            using (SolidBrush br = new SolidBrush(c))
            using (Pen pen = new Pen(BorderColor, 1f))
            {
                e.Graphics.FillPath(br, path);
                if (BorderColor.A > 0) e.Graphics.DrawPath(pen, path);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, rect, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    sealed class AppleSegmentedControl : Control
    {
        public string[] Items = new string[] { "Overview", "Gestures", "Settings" };
        private int _selectedIndex;
        public Action<int> OnSelectedChanged;

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value < 0 || value >= Items.Length || value == _selectedIndex) return;
                _selectedIndex = value;
                Invalidate();
                Action<int> cb = OnSelectedChanged;
                if (cb != null) cb(_selectedIndex);
            }
        }

        public AppleSegmentedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 36;
            Cursor = Cursors.Hand;
            Font = new Font("Segoe UI", 9f, FontStyle.Regular);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (Items.Length > 0)
            {
                int idx = (int)((e.X / (float)Math.Max(1, Width)) * Items.Length);
                idx = Math.Max(0, Math.Min(Items.Length - 1, idx));
                SelectedIndex = idx;
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle outer = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath outerPath = AppleGraphics.RoundedRect(outer, 10))
            using (SolidBrush trackBr = new SolidBrush(Color.FromArgb(28, 28, 30)))
            using (Pen borderPen = new Pen(Color.FromArgb(48, 48, 52), 1f))
            {
                e.Graphics.FillPath(trackBr, outerPath);
                e.Graphics.DrawPath(borderPen, outerPath);
            }

            if (Items.Length == 0) return;
            int pad = 3;
            float segW = (Width - pad * 2) / (float)Items.Length;
            Rectangle activeRect = new Rectangle(
                (int)Math.Round(pad + _selectedIndex * segW),
                pad,
                (int)Math.Round(segW) - 1,
                Height - pad * 2 - 1);

            using (GraphicsPath activePath = AppleGraphics.RoundedRect(activeRect, 8))
            using (SolidBrush activeBr = new SolidBrush(Color.FromArgb(62, 62, 66)))
            {
                e.Graphics.FillPath(activeBr, activePath);
            }

            for (int i = 0; i < Items.Length; i++)
            {
                Rectangle segRect = new Rectangle(
                    (int)Math.Round(pad + i * segW), 0, (int)Math.Round(segW), Height);
                bool sel = (i == _selectedIndex);
                Color fg = sel ? Color.FromArgb(255, 255, 255) : Color.FromArgb(152, 152, 157);
                using (Font f = new Font(Font.FontFamily, Font.Size, sel ? FontStyle.Bold : FontStyle.Regular))
                {
                    TextRenderer.DrawText(e.Graphics, Items[i], f, segRect, fg,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    sealed class AppleToggle : Control
    {
        private bool _checked;
        public Action<bool> OnChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
            }
        }

        public AppleToggle()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(44, 24);
            Cursor = Cursors.Hand;
        }

        protected override void OnClick(EventArgs e)
        {
            _checked = !_checked;
            Invalidate();
            Action<bool> cb = OnChanged;
            if (cb != null) cb(_checked);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle track = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = _checked ? Color.FromArgb(48, 209, 88) : Color.FromArgb(57, 57, 61);
            using (GraphicsPath path = AppleGraphics.RoundedRect(track, (Height - 1) / 2))
            using (SolidBrush br = new SolidBrush(fill))
            {
                e.Graphics.FillPath(br, path);
            }
            int knobSize = Height - 6;
            int knobX = _checked ? (Width - knobSize - 3) : 3;
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
            {
                e.Graphics.FillEllipse(shadow, knobX, 4, knobSize, knobSize);
            }
            using (SolidBrush knob = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(knob, knobX, 3, knobSize, knobSize);
            }
        }
    }

    sealed class AppleSlider : Control
    {
        public int Minimum = 30;
        public int Maximum = 300;
        private int _value = 100;
        private bool _dragging;
        public Action<int> OnValueChanged;

        public int Value
        {
            get { return _value; }
            set
            {
                int clamped = Math.Max(Minimum, Math.Min(Maximum, value));
                if (_value == clamped) return;
                _value = clamped;
                Invalidate();
            }
        }

        public AppleSlider()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = 24;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _dragging = true;
            UpdateFromX(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging) UpdateFromX(e.X);
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _dragging = false;
            base.OnMouseUp(e);
        }

        private void UpdateFromX(int x)
        {
            int pad = 9;
            float usable = Math.Max(1, Width - pad * 2);
            float t = Math.Max(0f, Math.Min(1f, (x - pad) / usable));
            int nv = (int)Math.Round(Minimum + t * (Maximum - Minimum));
            if (nv != _value)
            {
                _value = nv;
                Invalidate();
                Action<int> cb = OnValueChanged;
                if (cb != null) cb(_value);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = 9;
            int trackH = 4;
            int cy = Height / 2;
            int usable = Math.Max(1, Width - pad * 2);
            float t = (_value - Minimum) / (float)Math.Max(1, Maximum - Minimum);
            int knobX = pad + (int)Math.Round(t * usable);

            Rectangle fullTrack = new Rectangle(pad, cy - trackH / 2, usable, trackH);
            using (GraphicsPath tp = AppleGraphics.RoundedRect(fullTrack, 2))
            using (SolidBrush br = new SolidBrush(Color.FromArgb(62, 62, 66)))
            {
                e.Graphics.FillPath(br, tp);
            }

            if (knobX > pad)
            {
                Rectangle activeTrack = new Rectangle(pad, cy - trackH / 2, knobX - pad, trackH);
                using (GraphicsPath ap = AppleGraphics.RoundedRect(activeTrack, 2))
                using (SolidBrush abr = new SolidBrush(Color.FromArgb(10, 132, 255)))
                {
                    e.Graphics.FillPath(abr, ap);
                }
            }

            int kr = 8;
            using (SolidBrush sh = new SolidBrush(Color.FromArgb(80, 0, 0, 0)))
            {
                e.Graphics.FillEllipse(sh, knobX - kr, cy - kr + 1, kr * 2, kr * 2);
            }
            using (SolidBrush kb = new SolidBrush(Color.White))
            {
                e.Graphics.FillEllipse(kb, knobX - kr, cy - kr, kr * 2, kr * 2);
            }
        }
    }

    sealed class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private readonly Color BgColor = Color.FromArgb(13, 13, 15);
        private readonly Color CardColor = Color.FromArgb(28, 28, 30);
        private readonly Color DividerColor = Color.FromArgb(46, 46, 50);
        private readonly Color AppleBlue = Color.FromArgb(10, 132, 255);
        private readonly Color AppleGreen = Color.FromArgb(48, 209, 88);
        private readonly Color AppleOrange = Color.FromArgb(255, 159, 10);
        private readonly Color AppleRed = Color.FromArgb(255, 69, 58);
        private readonly Color TextPrimary = Color.FromArgb(245, 245, 247);
        private readonly Color TextSecondary = Color.FromArgb(152, 152, 157);
        private readonly Color TextTertiary = Color.FromArgb(99, 99, 102);

        private readonly AppConfig _config;
        private readonly InputInjector _injector;
        private readonly BluetoothRfcommServer _server;

        private Icon _appIcon;
        private NotifyIcon _tray;
        private ToolStripMenuItem _trayPauseItem;
        private ToolStripMenuItem _trayToggleItem;

        private AppleSegmentedControl _segmented;
        private Panel _pageOverview;
        private Panel _pageGestures;
        private Panel _pageSettings;

        private Panel _statusPill;
        private Color _dotColor = Color.FromArgb(255, 159, 10);
        private string _pillText = "Starting";
        private Panel _heroBadge;
        private Label _lblStatus;
        private Label _lblDevice;
        private Label _lblPackets;
        private AppleButton _btnToggleServer;
        private AppleButton _btnPause;

        private float _dpiScale = 1f;
        private int S(int v) { return (int)Math.Round(v * _dpiScale); }

        private bool _forceExit;

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            using (Graphics g = CreateGraphics())
            {
                _dpiScale = Math.Max(1f, g.DpiX / 96f);
            }
            _config = AppConfig.Load(AppConfig.DefaultPath);
            _injector = new InputInjector(_config, false);
            _server = new BluetoothRfcommServer(_injector);
            _appIcon = AppleGraphics.CreateTrackpadIcon();

            BuildUi();
            BuildTray();
            WireEvents();

            _server.Start();
            if (_config.StartMinimized)
            {
                WindowState = FormWindowState.Minimized;
                ShowInTaskbar = false;
                Hide();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDarkTitleBar();
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                int dark = 1;
                DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
            }
            catch
            {
            }
        }

        private void BuildUi()
        {
            Text = "Precision Trackpad";
            ClientSize = new Size(S(540), S(640));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgColor;
            ForeColor = TextPrimary;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Icon = _appIcon;

            // Top macOS-style Header
            Label title = new Label();
            title.Text = "Precision Trackpad";
            title.Font = new Font("Segoe UI", 15f, FontStyle.Bold);
            title.ForeColor = TextPrimary;
            title.Location = new Point(S(24), S(16));
            title.Size = new Size(S(330), S(32));
            Controls.Add(title);

            Label sub = new Label();
            sub.Text = "Bluetooth Receiver for Windows";
            sub.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            sub.ForeColor = TextSecondary;
            sub.Location = new Point(S(26), S(48));
            sub.Size = new Size(S(330), S(20));
            Controls.Add(sub);

            _statusPill = new Panel();
            _statusPill.Size = new Size(S(116), S(28));
            _statusPill.Location = new Point(S(400), S(24));
            _statusPill.BackColor = Color.Transparent;
            _statusPill.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, _statusPill.Width - 1, _statusPill.Height - 1);
                using (GraphicsPath p = AppleGraphics.RoundedRect(r, S(13)))
                using (SolidBrush br = new SolidBrush(Color.FromArgb(28, 28, 30)))
                using (Pen pen = new Pen(Color.FromArgb(56, 56, 58), 1f))
                {
                    e.Graphics.FillPath(br, p);
                    e.Graphics.DrawPath(pen, p);
                }
                int dotD = S(8);
                using (SolidBrush d = new SolidBrush(_dotColor))
                {
                    e.Graphics.FillEllipse(d, S(12), (_statusPill.Height - dotD) / 2, dotD, dotD);
                }
                Rectangle txtRect = new Rectangle(S(25), 0, _statusPill.Width - S(30), _statusPill.Height);
                TextRenderer.DrawText(e.Graphics, _pillText, new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    txtRect, TextPrimary, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            Controls.Add(_statusPill);

            // Apple Segmented Control
            _segmented = new AppleSegmentedControl();
            _segmented.Location = new Point(S(24), S(82));
            _segmented.Size = new Size(S(492), S(36));
            _segmented.OnSelectedChanged = SwitchTab;
            Controls.Add(_segmented);

            // Content pages
            Rectangle pageBounds = new Rectangle(0, S(130), S(540), S(510));

            _pageOverview = new Panel();
            _pageOverview.Bounds = pageBounds;
            _pageOverview.BackColor = BgColor;
            BuildOverviewPage(_pageOverview);
            Controls.Add(_pageOverview);

            _pageGestures = new Panel();
            _pageGestures.Bounds = pageBounds;
            _pageGestures.BackColor = BgColor;
            _pageGestures.Visible = false;
            BuildGesturesPage(_pageGestures);
            Controls.Add(_pageGestures);

            _pageSettings = new Panel();
            _pageSettings.Bounds = pageBounds;
            _pageSettings.BackColor = BgColor;
            _pageSettings.Visible = false;
            BuildSettingsPage(_pageSettings);
            Controls.Add(_pageSettings);
        }

        private void SwitchTab(int index)
        {
            _pageOverview.Visible = (index == 0);
            _pageGestures.Visible = (index == 1);
            _pageSettings.Visible = (index == 2);
        }

        private void BuildOverviewPage(Panel page)
        {
            // Friendly Hero Status Card
            AppleCard statusCard = CreateCard(S(24), S(4), S(492), S(118));
            page.Controls.Add(statusCard);

            _heroBadge = new Panel();
            _heroBadge.Location = new Point(S(20), S(24));
            _heroBadge.Size = new Size(S(52), S(52));
            _heroBadge.BackColor = Color.Transparent;
            _heroBadge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = new Rectangle(0, 0, _heroBadge.Width - 1, _heroBadge.Height - 1);
                Color tint = Color.FromArgb(42, _dotColor.R, _dotColor.G, _dotColor.B);
                using (SolidBrush br = new SolidBrush(tint))
                {
                    e.Graphics.FillEllipse(br, r);
                }
                int pad = S(13);
                Rectangle inner = new Rectangle(pad, pad, _heroBadge.Width - pad * 2, _heroBadge.Height - pad * 2);
                using (GraphicsPath gp = AppleGraphics.RoundedRect(inner, S(5)))
                using (Pen pen = new Pen(_dotColor, 2f))
                {
                    e.Graphics.DrawPath(pen, gp);
                }
                int dot = S(6);
                using (SolidBrush d = new SolidBrush(_dotColor))
                {
                    e.Graphics.FillEllipse(d, (_heroBadge.Width - dot) / 2, (_heroBadge.Height - dot) / 2, dot, dot);
                }
            };
            statusCard.Controls.Add(_heroBadge);

            _lblStatus = new Label();
            _lblStatus.Text = "Starting Bluetooth…";
            _lblStatus.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
            _lblStatus.ForeColor = TextPrimary;
            _lblStatus.AutoEllipsis = true;
            _lblStatus.Location = new Point(S(86), S(22));
            _lblStatus.Size = new Size(S(386), S(30));
            statusCard.Controls.Add(_lblStatus);

            _lblDevice = new Label();
            _lblDevice.Text = "Open Precision Trackpad on your phone and tap Connect";
            _lblDevice.ForeColor = TextSecondary;
            _lblDevice.Font = new Font("Segoe UI", 9.5f);
            _lblDevice.AutoEllipsis = true;
            _lblDevice.Location = new Point(S(86), S(54));
            _lblDevice.Size = new Size(S(386), S(22));
            statusCard.Controls.Add(_lblDevice);

            _lblPackets = new Label();
            _lblPackets.Text = "Waiting for your Android phone";
            _lblPackets.ForeColor = TextTertiary;
            _lblPackets.Font = new Font("Segoe UI", 8.5f);
            _lblPackets.Location = new Point(S(86), S(82));
            _lblPackets.Size = new Size(S(386), S(20));
            statusCard.Controls.Add(_lblPackets);

            // Friendly Action Pill Buttons
            _btnPause = new AppleButton();
            _btnPause.Text = "Pause Input";
            _btnPause.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            _btnPause.Location = new Point(S(24), S(138));
            _btnPause.Size = new Size(S(156), S(40));
            _btnPause.CornerRadius = S(12);
            _btnPause.NormalColor = AppleBlue;
            _btnPause.HoverColor = Color.FromArgb(46, 150, 255);
            _btnPause.PressedColor = Color.FromArgb(0, 113, 227);
            _btnPause.BorderColor = Color.Transparent;
            _btnPause.Click += delegate
            {
                _injector.Paused = !_injector.Paused;
                UpdateButtonLabels();
            };
            page.Controls.Add(_btnPause);

            AppleButton btnHide = new AppleButton();
            btnHide.Text = "Hide to Tray";
            btnHide.Location = new Point(S(192), S(138));
            btnHide.Size = new Size(S(156), S(40));
            btnHide.CornerRadius = S(12);
            btnHide.Click += delegate { HideToTray(); };
            page.Controls.Add(btnHide);

            _btnToggleServer = new AppleButton();
            _btnToggleServer.Text = "Turn Off";
            _btnToggleServer.Location = new Point(S(360), S(138));
            _btnToggleServer.Size = new Size(S(156), S(40));
            _btnToggleServer.CornerRadius = S(12);
            _btnToggleServer.Click += delegate
            {
                if (_server.IsRunning) _server.Stop();
                else _server.Start();
                UpdateButtonLabels();
            };
            page.Controls.Add(_btnToggleServer);

            // Friendly How to Connect Card
            page.Controls.Add(CreateSectionLabel("HOW TO CONNECT", S(28), S(196)));
            AppleCard guideCard = CreateCard(S(24), S(216), S(492), S(126));
            page.Controls.Add(guideCard);

            AddStepRow(guideCard, S(14), "1", "Keep Bluetooth ON on both your phone and laptop", true);
            AddStepRow(guideCard, S(52), "2", "Open Precision Trackpad on your Android phone", true);
            AddStepRow(guideCard, S(90), "3", "Tap Connect and choose this laptop from the list", false);

            // Friendly Gesture Summary Card
            page.Controls.Add(CreateSectionLabel("TRACKPAD GESTURES", S(28), S(358)));
            AppleCard gestureCard = CreateCard(S(24), S(378), S(492), S(116));
            page.Controls.Add(gestureCard);

            AddGestureHint(gestureCard, S(12), "1 Finger", "Move cursor · Tap to click · Double-tap & hold to drag", true);
            AddGestureHint(gestureCard, S(38), "2 Fingers", "Smooth scroll · Tap to right-click · Pinch to zoom", true);
            AddGestureHint(gestureCard, S(64), "3 Fingers", "Swipe up/down for Tasks & Desktop · Left/right for Alt+Tab", true);
            AddGestureHint(gestureCard, S(90), "4 Fingers", "Swipe left/right to switch Virtual Desktops", false);
        }

        private void AddStepRow(Panel parent, int y, string num, string text, bool divider)
        {
            Panel badge = new Panel();
            badge.Location = new Point(S(18), y);
            badge.Size = new Size(S(24), S(24));
            badge.BackColor = Color.Transparent;
            badge.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush br = new SolidBrush(Color.FromArgb(40, 10, 132, 255)))
                {
                    e.Graphics.FillEllipse(br, 0, 0, badge.Width - 1, badge.Height - 1);
                }
                TextRenderer.DrawText(e.Graphics, num, new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    new Rectangle(0, 0, badge.Width, badge.Height), AppleBlue,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            };
            parent.Controls.Add(badge);

            Label lbl = new Label();
            lbl.Text = text;
            lbl.ForeColor = TextPrimary;
            lbl.Font = new Font("Segoe UI", 9.2f);
            lbl.Location = new Point(S(52), y + S(2));
            lbl.Size = new Size(S(420), S(22));
            parent.Controls.Add(lbl);

            if (divider) AddDivider(parent, S(52), y + S(31), S(420));
        }

        private void AddGestureHint(Panel parent, int y, string fingers, string desc, bool divider)
        {
            Label f = new Label();
            f.Text = fingers;
            f.ForeColor = AppleBlue;
            f.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            f.Location = new Point(S(18), y);
            f.Size = new Size(S(78), S(20));
            parent.Controls.Add(f);

            Label d = new Label();
            d.Text = desc;
            d.ForeColor = TextSecondary;
            d.Font = new Font("Segoe UI", 8.8f);
            d.Location = new Point(S(98), y);
            d.Size = new Size(S(376), S(20));
            parent.Controls.Add(d);

            if (divider) AddDivider(parent, S(18), y + S(22), S(456));
        }

        private void BuildGesturesPage(Panel page)
        {
            Panel scroll = new Panel();
            scroll.Location = new Point(0, 0);
            scroll.Size = new Size(page.Width, page.Height);
            scroll.AutoScroll = true;
            scroll.BackColor = BgColor;
            page.Controls.Add(scroll);

            AppleCard group = CreateCard(S(24), S(4), S(472), S(546));
            scroll.Controls.Add(group);

            int y = S(12);
            y = AddGestureRow(group, y, "2-Finger Tap", _config.ActTap2, delegate(string v) { _config.ActTap2 = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "3-Finger Tap", _config.ActTap3, delegate(string v) { _config.ActTap3 = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "4-Finger Tap", _config.ActTap4, delegate(string v) { _config.ActTap4 = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "3-Finger Swipe Up", _config.ActSwipe3Up, delegate(string v) { _config.ActSwipe3Up = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "3-Finger Swipe Down", _config.ActSwipe3Down, delegate(string v) { _config.ActSwipe3Down = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "3-Finger Swipe Left", _config.ActSwipe3Left, delegate(string v) { _config.ActSwipe3Left = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "3-Finger Swipe Right", _config.ActSwipe3Right, delegate(string v) { _config.ActSwipe3Right = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "4-Finger Swipe Up", _config.ActSwipe4Up, delegate(string v) { _config.ActSwipe4Up = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "4-Finger Swipe Down", _config.ActSwipe4Down, delegate(string v) { _config.ActSwipe4Down = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "4-Finger Swipe Left", _config.ActSwipe4Left, delegate(string v) { _config.ActSwipe4Left = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "4-Finger Swipe Right", _config.ActSwipe4Right, delegate(string v) { _config.ActSwipe4Right = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "Left Edge Swipe", _config.ActEdgeLeft, delegate(string v) { _config.ActEdgeLeft = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "Right Edge Swipe", _config.ActEdgeRight, delegate(string v) { _config.ActEdgeRight = v; SaveCfg(); }, true);
            y = AddGestureRow(group, y, "Top Edge Swipe", _config.ActEdgeTop, delegate(string v) { _config.ActEdgeTop = v; SaveCfg(); }, false);

            Label note = new Label();
            note.Text = "With Continuous 3-Finger Alt+Tab enabled in Settings, horizontal\r\n3-finger swipes open the live Windows app switcher overlay.";
            note.ForeColor = TextSecondary;
            note.Font = new Font("Segoe UI", 8.5f);
            note.Location = new Point(S(28), S(558));
            note.Size = new Size(S(460), S(42));
            scroll.Controls.Add(note);
        }

        private int AddGestureRow(Panel parent, int y, string label, string current, Action<string> setter, bool divider)
        {
            Label lbl = new Label();
            lbl.Text = label;
            lbl.ForeColor = TextPrimary;
            lbl.Font = new Font("Segoe UI", 9.2f);
            lbl.Location = new Point(S(18), y + S(4));
            lbl.Size = new Size(S(182), S(24));
            parent.Controls.Add(lbl);

            ComboBox cb = new ComboBox();
            cb.DropDownStyle = ComboBoxStyle.DropDownList;
            cb.FlatStyle = FlatStyle.Flat;
            cb.BackColor = Color.FromArgb(44, 44, 46);
            cb.ForeColor = TextPrimary;
            cb.Location = new Point(S(204), y);
            cb.Size = new Size(S(250), S(28));
            cb.Items.AddRange(GestureActions.All);
            int idx = Array.IndexOf(GestureActions.All, current);
            cb.SelectedIndex = idx >= 0 ? idx : 0;
            cb.SelectedIndexChanged += delegate
            {
                if (cb.SelectedItem != null) setter(cb.SelectedItem.ToString());
            };
            parent.Controls.Add(cb);

            if (divider) AddDivider(parent, S(18), y + S(34), S(436));
            return y + S(38);
        }

        private void BuildSettingsPage(Panel page)
        {
            Panel scroll = new Panel();
            scroll.Location = new Point(0, 0);
            scroll.Size = new Size(page.Width, page.Height);
            scroll.AutoScroll = true;
            scroll.BackColor = BgColor;
            page.Controls.Add(scroll);

            scroll.Controls.Add(CreateSectionLabel("TRACKING & SCROLL", S(28), 0));
            AppleCard sliderCard = CreateCard(S(24), S(20), S(472), S(174));
            scroll.Controls.Add(sliderCard);

            int y = S(14);
            y = AddSliderRow(sliderCard, y, "Cursor Speed", _config.CursorSpeed, 30, 300, delegate(double v) { _config.CursorSpeed = v; SaveCfg(); }, true);
            y = AddSliderRow(sliderCard, y, "Scroll Speed", _config.ScrollSpeed, 30, 300, delegate(double v) { _config.ScrollSpeed = v; SaveCfg(); }, true);
            AddSliderRow(sliderCard, y, "Pinch Zoom Speed", _config.ZoomSpeed, 30, 300, delegate(double v) { _config.ZoomSpeed = v; SaveCfg(); }, false);

            scroll.Controls.Add(CreateSectionLabel("BEHAVIOR", S(28), S(208)));
            AppleCard toggleCard = CreateCard(S(24), S(228), S(472), S(264));
            scroll.Controls.Add(toggleCard);

            int ty = S(8);
            ty = AddToggleRow(toggleCard, ty, "Pointer acceleration", _config.PointerAcceleration, delegate(bool b) { _config.PointerAcceleration = b; SaveCfg(); }, true);
            ty = AddToggleRow(toggleCard, ty, "Natural scrolling", _config.NaturalScroll, delegate(bool b) { _config.NaturalScroll = b; SaveCfg(); }, true);
            ty = AddToggleRow(toggleCard, ty, "Continuous 3-finger Alt+Tab", _config.ContinuousAltTab, delegate(bool b) { _config.ContinuousAltTab = b; SaveCfg(); }, true);
            ty = AddToggleRow(toggleCard, ty, "Swap left and right buttons", _config.SwapButtons, delegate(bool b) { _config.SwapButtons = b; SaveCfg(); }, true);
            ty = AddToggleRow(toggleCard, ty, "Minimize to tray on close", _config.MinimizeToTray, delegate(bool b) { _config.MinimizeToTray = b; SaveCfg(); }, true);
            ty = AddToggleRow(toggleCard, ty, "Start minimized in tray", _config.StartMinimized, delegate(bool b) { _config.StartMinimized = b; SaveCfg(); }, true);
            AddToggleRow(toggleCard, ty, "Launch at Windows startup", _config.AutoStartWindows, delegate(bool b)
            {
                _config.AutoStartWindows = b;
                UpdateAutoStartRegistry(b);
                SaveCfg();
            }, false);

            scroll.Controls.Add(CreateSectionLabel("SOFTWARE UPDATE", S(28), S(506)));
            AppleCard updateCard = CreateCard(S(24), S(526), S(472), S(74));
            scroll.Controls.Add(updateCard);

            Label verLbl = new Label();
            verLbl.Text = "Version 1.1.0";
            verLbl.ForeColor = TextPrimary;
            verLbl.Font = new Font("Segoe UI", 9.8f, FontStyle.Bold);
            verLbl.Location = new Point(S(20), S(14));
            verLbl.Size = new Size(S(260), S(22));
            updateCard.Controls.Add(verLbl);

            Label updStatusLbl = new Label();
            updStatusLbl.Text = "Check GitHub for the latest receiver";
            updStatusLbl.ForeColor = TextSecondary;
            updStatusLbl.Font = new Font("Segoe UI", 8.5f);
            updStatusLbl.AutoEllipsis = true;
            updStatusLbl.Location = new Point(S(20), S(38));
            updStatusLbl.Size = new Size(S(286), S(20));
            updateCard.Controls.Add(updStatusLbl);

            AppleButton btnUpdate = new AppleButton();
            btnUpdate.Text = "Check";
            btnUpdate.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnUpdate.Location = new Point(S(318), S(19));
            btnUpdate.Size = new Size(S(134), S(36));
            btnUpdate.CornerRadius = S(10);
            btnUpdate.NormalColor = AppleBlue;
            btnUpdate.HoverColor = Color.FromArgb(46, 150, 255);
            btnUpdate.PressedColor = Color.FromArgb(0, 113, 227);
            btnUpdate.BorderColor = Color.Transparent;
            btnUpdate.Click += delegate
            {
                if (btnUpdate.Text == "Update Now")
                {
                    DownloadAndApplySelfUpdate(updStatusLbl, btnUpdate);
                }
                else
                {
                    CheckForWindowsUpdate(updStatusLbl, btnUpdate);
                }
            };
            updateCard.Controls.Add(btnUpdate);

            Panel spacer = new Panel();
            spacer.Location = new Point(0, S(608));
            spacer.Size = new Size(S(10), S(16));
            scroll.Controls.Add(spacer);
        }

        private void CheckForWindowsUpdate(Label statusLbl, AppleButton btn)
        {
            btn.Enabled = false;
            statusLbl.Text = "Checking GitHub…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(
                        "https://api.github.com/repos/Rshah916/PrecisionTrackpad/releases/latest");
                    req.UserAgent = "PrecisionTrackpad-Windows";
                    req.Accept = "application/vnd.github+json";
                    req.Timeout = 7000;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string json = sr.ReadToEnd();
                        DateTime localUtc = File.GetLastWriteTimeUtc(Application.ExecutablePath);
                        bool hasNewer = false;
                        int idx = json.IndexOf("PrecisionTrackpadReceiver.exe", StringComparison.OrdinalIgnoreCase);
                        if (idx >= 0)
                        {
                            int uIdx = json.IndexOf("\"updated_at\":\"", idx, StringComparison.OrdinalIgnoreCase);
                            if (uIdx > 0)
                            {
                                uIdx += 14;
                                int endIdx = json.IndexOf('"', uIdx);
                                if (endIdx > uIdx)
                                {
                                    string iso = json.Substring(uIdx, endIdx - uIdx);
                                    DateTime remoteUtc;
                                    if (DateTime.TryParse(iso, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out remoteUtc))
                                    {
                                        hasNewer = remoteUtc > localUtc.AddMinutes(2);
                                    }
                                }
                            }
                        }
                        Ui(delegate
                        {
                            btn.Enabled = true;
                            btn.Text = "Update Now";
                            statusLbl.Text = hasNewer
                                ? "Newer version available on GitHub!"
                                : "You're up to date · Tap to reinstall";
                        });
                    }
                }
                catch
                {
                    Ui(delegate
                    {
                        btn.Enabled = true;
                        btn.Text = "Update Now";
                        statusLbl.Text = "Check failed · Tap to download latest";
                    });
                }
            });
        }

        private void DownloadAndApplySelfUpdate(Label statusLbl, AppleButton btn)
        {
            btn.Enabled = false;
            statusLbl.Text = "Downloading update…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                    string tempExe = Path.Combine(Path.GetTempPath(), "PrecisionTrackpadReceiver_update.exe");
                    using (WebClient wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "PrecisionTrackpad-Windows");
                        wc.DownloadFile(
                            "https://github.com/Rshah916/PrecisionTrackpad/releases/download/latest/PrecisionTrackpadReceiver.exe",
                            tempExe);
                    }
                    FileInfo fi = new FileInfo(tempExe);
                    if (!fi.Exists || fi.Length < 20000)
                    {
                        throw new Exception("Downloaded file is invalid.");
                    }

                    string targetExe = Application.ExecutablePath;
                    string pid = Process.GetCurrentProcess().Id.ToString();
                    string batPath = Path.Combine(Path.GetTempPath(), "pt_apply_update.bat");
                    string bat = "@echo off\r\n" +
                                 ":wait\r\n" +
                                 "tasklist /FI \"PID eq " + pid + "\" 2>NUL | find /I \"" + pid + "\" >NUL\r\n" +
                                 "if not errorlevel 1 (\r\n" +
                                 "  timeout /t 1 /nobreak >NUL\r\n" +
                                 "  goto wait\r\n" +
                                 ")\r\n" +
                                 "copy /Y \"" + tempExe + "\" \"" + targetExe + "\" >NUL\r\n" +
                                 "del \"" + tempExe + "\" >NUL\r\n" +
                                 "start \"\" \"" + targetExe + "\"\r\n" +
                                 "del \"%~f0\"\r\n";
                    File.WriteAllText(batPath, bat, Encoding.ASCII);

                    Ui(delegate
                    {
                        statusLbl.Text = "Restarting with new version…";
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = "cmd.exe";
                        psi.Arguments = "/c \"" + batPath + "\"";
                        psi.WindowStyle = ProcessWindowStyle.Hidden;
                        psi.CreateNoWindow = true;
                        Process.Start(psi);
                        _forceExit = true;
                        Close();
                    });
                }
                catch (Exception ex)
                {
                    Ui(delegate
                    {
                        btn.Enabled = true;
                        statusLbl.Text = "Update failed: " + ex.Message;
                    });
                }
            });
        }

        private int AddSliderRow(Panel parent, int y, string label, double val, int minPct, int maxPct, Action<double> setter, bool divider)
        {
            Label lbl = new Label();
            lbl.Text = label;
            lbl.ForeColor = TextPrimary;
            lbl.Location = new Point(S(20), y);
            lbl.Size = new Size(S(220), S(22));
            parent.Controls.Add(lbl);

            Label valLbl = new Label();
            valLbl.Text = val.ToString("F2") + "×";
            valLbl.ForeColor = AppleBlue;
            valLbl.Font = new Font("Segoe UI", 9.2f, FontStyle.Bold);
            valLbl.TextAlign = ContentAlignment.MiddleRight;
            valLbl.Location = new Point(S(400), y);
            valLbl.Size = new Size(S(72), S(22));
            parent.Controls.Add(valLbl);

            AppleSlider sl = new AppleSlider();
            sl.Minimum = minPct;
            sl.Maximum = maxPct;
            sl.Value = Math.Max(minPct, Math.Min(maxPct, (int)Math.Round(val * 100.0)));
            sl.Location = new Point(S(16), y + S(22));
            sl.Size = new Size(S(460), S(24));
            sl.OnValueChanged = delegate(int iv)
            {
                double v = iv / 100.0;
                valLbl.Text = v.ToString("F2") + "×";
                setter(v);
            };
            parent.Controls.Add(sl);

            if (divider) AddDivider(parent, S(20), y + S(50), S(452));
            return y + S(56);
        }

        private int AddToggleRow(Panel parent, int y, string text, bool initial, Action<bool> setter, bool divider)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.ForeColor = TextPrimary;
            lbl.Font = new Font("Segoe UI", 9.5f);
            lbl.Location = new Point(S(20), y + S(6));
            lbl.Size = new Size(S(380), S(24));
            parent.Controls.Add(lbl);

            AppleToggle tg = new AppleToggle();
            tg.Checked = initial;
            tg.Size = new Size(S(44), S(24));
            tg.Location = new Point(S(426), y + S(5));
            tg.OnChanged = setter;
            parent.Controls.Add(tg);

            if (divider) AddDivider(parent, S(20), y + S(34), S(452));
            return y + S(36);
        }

        private AppleCard CreateCard(int x, int y, int w, int h)
        {
            AppleCard c = new AppleCard();
            c.Location = new Point(x, y);
            c.Size = new Size(w, h);
            c.CornerRadius = S(14);
            c.FillColor = CardColor;
            return c;
        }

        private void AddDivider(Panel parent, int x, int y, int w)
        {
            Panel line = new Panel();
            line.Location = new Point(x, y);
            line.Size = new Size(w, 1);
            line.BackColor = DividerColor;
            parent.Controls.Add(line);
        }

        private Label CreateSectionLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.UseMnemonic = false;
            l.Text = text;
            l.ForeColor = TextSecondary;
            l.Font = new Font("Segoe UI", 7.8f, FontStyle.Bold);
            l.Location = new Point(x, y);
            l.Size = new Size(S(360), S(18));
            return l;
        }

        private void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Open Precision Trackpad", null, delegate { ShowFromTray(); });
            menu.Items.Add(new ToolStripSeparator());
            _trayPauseItem = new ToolStripMenuItem("Pause Input", null, delegate
            {
                _injector.Paused = !_injector.Paused;
                UpdateButtonLabels();
            });
            menu.Items.Add(_trayPauseItem);
            _trayToggleItem = new ToolStripMenuItem("Stop Receiver", null, delegate
            {
                if (_server.IsRunning) _server.Stop();
                else _server.Start();
                UpdateButtonLabels();
            });
            menu.Items.Add(_trayToggleItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, delegate
            {
                _forceExit = true;
                Close();
            });

            _tray = new NotifyIcon();
            _tray.Text = "Precision Trackpad";
            _tray.Icon = _appIcon;
            _tray.ContextMenuStrip = menu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { ShowFromTray(); };
        }

        private void WireEvents()
        {
            _injector.OnLog = delegate(string msg) { AppendLog(msg); };
            _server.OnLog = delegate(string msg) { AppendLog(msg); };
            _server.OnStatusChanged = delegate(string status, bool active)
            {
                Ui(delegate
                {
                    _lblStatus.Text = active ? "Ready to Connect" : "Bluetooth Unavailable";
                    _lblDevice.Text = active ? "Open Precision Trackpad on your phone and tap Connect" : status;
                    _dotColor = active ? AppleOrange : AppleRed;
                    _pillText = active ? "Ready" : "Offline";
                    _statusPill.Invalidate();
                    _heroBadge.Invalidate();
                    UpdateButtonLabels();
                });
            };
            _server.OnClientConnected = delegate(string name)
            {
                Ui(delegate
                {
                    _lblStatus.Text = "Connected to " + name;
                    _lblDevice.Text = "Your phone is controlling this laptop";
                    _dotColor = AppleGreen;
                    _pillText = "Connected";
                    _statusPill.Invalidate();
                    _heroBadge.Invalidate();
                });
            };
            _server.OnClientDisconnected = delegate
            {
                Ui(delegate
                {
                    _lblStatus.Text = "Ready to Connect";
                    _lblDevice.Text = "Open Precision Trackpad on your phone and tap Connect";
                    _lblPackets.Text = "Waiting for your Android phone";
                    _dotColor = AppleOrange;
                    _pillText = "Ready";
                    _statusPill.Invalidate();
                    _heroBadge.Invalidate();
                });
            };
            _server.OnStats = delegate(long count)
            {
                Ui(delegate
                {
                    _lblPackets.Text = count.ToString("N0") + " gestures received";
                });
            };
        }

        private void UpdateButtonLabels()
        {
            if (_btnToggleServer != null) _btnToggleServer.Text = _server.IsRunning ? "Turn Off" : "Turn On";
            if (_btnPause != null) _btnPause.Text = _injector.Paused ? "Resume Input" : "Pause Input";
            if (_trayToggleItem != null) _trayToggleItem.Text = _server.IsRunning ? "Turn Off Receiver" : "Turn On Receiver";
            if (_trayPauseItem != null) _trayPauseItem.Text = _injector.Paused ? "Resume Input" : "Pause Input";
        }

        private void AppendLog(string msg)
        {
        }

        private void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(a); } catch { }
        }

        private void SaveCfg()
        {
            _config.Save(AppConfig.DefaultPath);
        }

        private void UpdateAutoStartRegistry(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enable)
                    {
                        key.SetValue("PrecisionTrackpadReceiver", "\"" + Application.ExecutablePath + "\"");
                    }
                    else
                    {
                        key.DeleteValue("PrecisionTrackpadReceiver", false);
                    }
                }
            }
            catch
            {
            }
        }

        private void HideToTray()
        {
            Hide();
            ShowInTaskbar = false;
            _tray.ShowBalloonTip(1800, "Precision Trackpad", "Running in the background. Double-click the tray icon to open.", ToolTipIcon.Info);
        }

        private void ShowFromTray()
        {
            Show();
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_forceExit && _config.MinimizeToTray && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            _server.Stop();
            _injector.ReleaseHeldStates();
            if (_tray != null)
            {
                _tray.Visible = false;
                _tray.Dispose();
            }
            if (_appIcon != null)
            {
                _appIcon.Dispose();
            }
            base.OnFormClosing(e);
        }
    }

    static class SelfTest
    {
        public static int Run()
        {
            List<string> failures = new List<string>();

            // 1. Struct sizes
            int expectedInputSize = IntPtr.Size == 8 ? 40 : 28;
            if (InputInjector.InputStructSize != expectedInputSize)
                failures.Add("INPUT struct size mismatch: got " + InputInjector.InputStructSize + ", expected " + expectedInputSize);
            if (BluetoothRfcommServer.SockAddrBthSize != 30)
                failures.Add("SOCKADDR_BTH size mismatch: got " + BluetoothRfcommServer.SockAddrBthSize + ", expected 30");

            // 2. Codec encode + fragmented stream + noise resync + checksum reject
            byte[] moveFrame = PacketCodec.Encode(Protocol.MsgMove, new byte[] { 0x10, 0x00, 0xF0, 0xFF, 0x00 });
            byte[] gestFrame = PacketCodec.Encode(Protocol.MsgGesture, new byte[] { Protocol.GestSwipe3Up, Protocol.PhaseInstant, 0x00, 0x00 });
            byte[] textBytes = Encoding.UTF8.GetBytes("HelloTrackpad!");
            byte[] textFrame = PacketCodec.Encode(Protocol.MsgText, textBytes);

            byte[] badFrame = (byte[])moveFrame.Clone();
            badFrame[badFrame.Length - 1] ^= 0xFF; // corrupt checksum

            MemoryStream ms = new MemoryStream();
            ms.Write(new byte[] { 0x55, 0x12, 0xFF }, 0, 3); // leading noise
            ms.Write(badFrame, 0, badFrame.Length);           // corrupted packet
            ms.Write(moveFrame, 0, moveFrame.Length);         // valid
            ms.Write(gestFrame, 0, gestFrame.Length);         // valid
            ms.Write(textFrame, 0, textFrame.Length);         // valid
            byte[] stream = ms.ToArray();

            PacketCodec codec = new PacketCodec();
            List<PacketFrame> decoded = new List<PacketFrame>();
            // Feed 1 byte at a time to stress fragmentation
            for (int i = 0; i < stream.Length; i++)
            {
                decoded.AddRange(codec.Feed(new byte[] { stream[i] }, 1));
            }
            if (decoded.Count != 3)
                failures.Add("Expected 3 valid frames after noise/corruption, got " + decoded.Count);
            else
            {
                if (decoded[0].Type != Protocol.MsgMove) failures.Add("Frame 0 type mismatch");
                if (decoded[1].Type != Protocol.MsgGesture) failures.Add("Frame 1 type mismatch");
                if (decoded[2].Type != Protocol.MsgText || Encoding.UTF8.GetString(decoded[2].Payload) != "HelloTrackpad!")
                    failures.Add("Frame 2 text mismatch");
            }

            // 3. Subpixel accumulator & acceleration
            AppConfig cfg = new AppConfig();
            cfg.CursorSpeed = 1.0;
            cfg.PointerAcceleration = false;
            InputInjector inj = new InputInjector(cfg, true);
            int dx, dy;
            inj.ComputeMoveDelta(2, 0, out dx, out dy); // 0.5 px
            if (dx != 0 || dy != 0) failures.Add("Expected fractional carry on first 0.5px move");
            inj.ComputeMoveDelta(2, 0, out dx, out dy); // +0.5 px = 1.0 px total
            if (dx != 1 || dy != 0) failures.Add("Expected accumulated 1px move, got " + dx);

            // 4. Continuous Alt+Tab state machine
            inj.HandleGesture(Protocol.GestSwipe3Right, Protocol.PhaseBegin, 0);
            if (!inj.AltTabActive) failures.Add("Alt+Tab should be active after PhaseBegin");
            inj.HandleGesture(Protocol.GestSwipe3Right, Protocol.PhaseUpdate, 1);
            inj.HandleGesture(Protocol.GestSwipe3Right, Protocol.PhaseEnd, 0);
            if (inj.AltTabActive) failures.Add("Alt+Tab should release after PhaseEnd");

            // 5. Scroll / Zoom / Button / Gesture dispatch dry run
            inj.Button(Protocol.BtnLeft, Protocol.BtnClick);
            inj.Scroll(120, -120);
            inj.Zoom(60, true);
            inj.HandleGesture(Protocol.GestSwipe4Left, Protocol.PhaseInstant, 0);
            if (inj.DryRunLog.Count < 7)
                failures.Add("Expected >= 7 dry-run injector events, got " + inj.DryRunLog.Count);

            // 6. Config round-trip
            string tmpCfg = Path.Combine(Path.GetTempPath(), "pt_selftest_" + Guid.NewGuid().ToString("N") + ".ini");
            try
            {
                cfg.CursorSpeed = 2.25;
                cfg.NaturalScroll = false;
                cfg.ActTap3 = GestureActions.MiddleClick;
                cfg.Save(tmpCfg);
                AppConfig loaded = AppConfig.Load(tmpCfg);
                if (Math.Abs(loaded.CursorSpeed - 2.25) > 0.01) failures.Add("Config CursorSpeed round-trip failed");
                if (loaded.NaturalScroll != false) failures.Add("Config NaturalScroll round-trip failed");
                if (loaded.ActTap3 != GestureActions.MiddleClick) failures.Add("Config ActTap3 round-trip failed");
            }
            finally
            {
                if (File.Exists(tmpCfg)) File.Delete(tmpCfg);
            }

            if (failures.Count == 0)
            {
                Console.WriteLine("PASS: All 6 self-tests passed.");
                Console.WriteLine("  INPUT size: " + InputInjector.InputStructSize + " bytes (arch " + (IntPtr.Size * 8) + "-bit)");
                Console.WriteLine("  SOCKADDR_BTH size: " + BluetoothRfcommServer.SockAddrBthSize + " bytes");
                Console.WriteLine("  Decoded frames: " + decoded.Count);
                Console.WriteLine("  Dry-run events: " + inj.DryRunLog.Count);
                return 0;
            }
            else
            {
                Console.WriteLine("FAIL:");
                foreach (string f in failures) Console.WriteLine("  - " + f);
                return 1;
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && args[0] == "--self-test")
            {
                return SelfTest.Run();
            }

            try { SetProcessDPIAware(); } catch { }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                LogCrash(e.Exception);
                MessageBox.Show("Unexpected error: " + e.Exception.Message, "Precision Trackpad", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                if (ex != null) LogCrash(ex);
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        private static void LogCrash(Exception ex)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrecisionTrackpad");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "error.log"), DateTime.Now.ToString("s") + " " + ex.ToString() + "\r\n\r\n");
            }
            catch
            {
            }
        }
    }
}
