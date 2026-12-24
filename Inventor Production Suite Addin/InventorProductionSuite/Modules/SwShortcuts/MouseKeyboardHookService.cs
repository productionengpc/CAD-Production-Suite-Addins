using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using InventorProductionSuite.Core;
using Point = System.Drawing.Point;

namespace InventorProductionSuite.Modules.SwShortcuts;

/// <summary>
/// Lightweight Win32 WH_MOUSE_LL + WH_KEYBOARD_LL hook engine scoped strictly to Autodesk Inventor's
/// active graphics viewport. Drives the SolidWorks-style 4/8/12-direction radial Mouse Gestures,
/// S-Key floating cursor toolbar, and custom keyboard shortcuts with zero impact on typing or dialogs.
/// </summary>
public sealed class MouseKeyboardHookService : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;

    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;

    private const int WmMouseMove = 0x0200;
    private const int WmRButtonDown = 0x0204;
    private const int WmRButtonUp = 0x0205;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmXButtonDown = 0x020B;
    private const int WmXButtonUp = 0x020C;

    private const int XButton1 = 0x0001;
    private const int XButton2 = 0x0002;

    private const uint InputMouse = 0;
    private const uint MouseEventFRightDown = 0x0008;
    private const uint MouseEventFRightUp = 0x0010;
    private const uint MouseEventFMiddleDown = 0x0020;
    private const uint MouseEventFMiddleUp = 0x0040;

    private static readonly UIntPtr SyntheticTag = new(0x49505347); // "IPSG"

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectStruct { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public PointStruct pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RectStruct rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InputStruct
    {
        public uint type;
        public MouseInputStruct mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInputStruct
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(PointStruct pt);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RectStruct lpRect);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GuiThreadInfo lpgui);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, InputStruct[] pInputs, int cbSize);

    private readonly Inventor.Application _app;
    private readonly IntPtr _inventorMainHwnd;
    private readonly uint _inventorThreadId;
    private readonly uint _inventorPid;
    private readonly Control _uiInvoker;
    private readonly GestureWheelOverlayForm _wheelOverlay;

    private ShortcutProfile _profile;
    private IntPtr _mouseHook = IntPtr.Zero;
    private IntPtr _keyboardHook = IntPtr.Zero;
    private HookProc? _mouseProc;
    private HookProc? _keyboardProc;

    // Live mouse-gesture state
    private bool _isTracking;
    private bool _gestureActivated;
    private Point _dragStart;
    private GestureContext _dragContext;
    private int _activeSector = -1;
    private SKeyQuickBarForm? _activeSBar;

    public ShortcutProfile Profile => _profile;
    public bool IsCustomizerOpen { get; set; }

    public MouseKeyboardHookService(Inventor.Application app, ShortcutProfile profile)
    {
        _app = app;
        _profile = profile;
        _inventorMainHwnd = (IntPtr)app.MainFrameHWND;
        _inventorThreadId = GetWindowThreadProcessId(_inventorMainHwnd, out _inventorPid);
        if (_inventorPid == 0) _inventorPid = (uint)Process.GetCurrentProcess().Id;

        // Hidden WinForms control created on Inventor's main UI thread for thread-safe BeginInvoke marshaling
        _uiInvoker = new Control();
        _ = _uiInvoker.Handle;

        _wheelOverlay = new GestureWheelOverlayForm();
        _ = _wheelOverlay.Handle;
    }

    public void Start()
    {
        if (_mouseHook != IntPtr.Zero || _keyboardHook != IntPtr.Zero) return;

        using Process curProc = Process.GetCurrentProcess();
        using ProcessModule? curMod = curProc.MainModule;
        IntPtr hMod = GetModuleHandle(curMod?.ModuleName);

        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;

        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, hMod, 0);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, hMod, 0);

        InventorCommandCatalog.ApplyNativeInventorShortcuts(_app, _profile);
        SuiteLogger.Info($"MouseKeyboardHookService started (mouseHook={_mouseHook != IntPtr.Zero}, kbdHook={_keyboardHook != IntPtr.Zero}).");
    }

    public void UpdateProfile(ShortcutProfile newProfile)
    {
        _profile = newProfile;
        InventorCommandCatalog.ApplyNativeInventorShortcuts(_app, _profile);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _profile.EnableMouseGestures && !IsCustomizerOpen)
        {
            MsLlHookStruct info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);

            // Ignore our own synthetic click replay
            if (info.dwExtraInfo == SyntheticTag)
                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);

            int msg = wParam.ToInt32();

            if (!_isTracking)
            {
                if (IsTriggerDown(msg, info.mouseData) && IsInventorGraphicsViewportUnderCursor(info.pt))
                {
                    _isTracking = true;
                    _gestureActivated = false;
                    _activeSector = -1;
                    _dragStart = new Point(info.pt.X, info.pt.Y);
                    _dragContext = GestureContext.Part;

                    // Swallow trigger-down so Inventor doesn't immediately open its native Marking Menu on drag
                    return (IntPtr)1;
                }
            }
            else
            {
                if (msg == WmMouseMove)
                {
                    double dx = info.pt.X - _dragStart.X;
                    double dy = info.pt.Y - _dragStart.Y;
                    double dist = Math.Sqrt(dx * dx + dy * dy);

                    if (!_gestureActivated && dist >= _profile.DragThresholdPx)
                    {
                        _gestureActivated = true;
                        Point startPt = _dragStart;
                        Point curPt = new(info.pt.X, info.pt.Y);
                        BeginInvokeUi(() =>
                        {
                            _dragContext = InventorCommandCatalog.DetectCurrentContext(_app);
                            _wheelOverlay.ShowWheel(startPt, curPt, _dragContext, _profile);
                            _activeSector = _wheelOverlay.UpdateCursor(curPt);
                        });
                    }
                    else if (_gestureActivated)
                    {
                        Point curPt = new(info.pt.X, info.pt.Y);
                        _activeSector = ShortcutProfile.ComputeSectorIndex(dx, dy, _profile.DirectionCount, _profile.DragThresholdPx);
                        BeginInvokeUi(() => _wheelOverlay.UpdateCursor(curPt));
                    }
                }
                else if (IsTriggerUp(msg, info.mouseData))
                {
                    bool wasGesture = _gestureActivated;
                    int finalSector = _activeSector;
                    GestureTriggerMode mode = _profile.TriggerMode;

                    _isTracking = false;
                    _gestureActivated = false;
                    _activeSector = -1;

                    if (wasGesture)
                    {
                        BeginInvokeUi(() =>
                        {
                            _wheelOverlay.HideWheel();
                            if (finalSector >= 0)
                            {
                                GestureSlot? slot = _profile.GetSlotForActiveSector(_dragContext, finalSector);
                                if (slot is not null && !string.IsNullOrWhiteSpace(slot.CommandInternalName))
                                {
                                    if (!InventorCommandCatalog.TryExecuteCommand(_app, slot.CommandInternalName, out string? err) && !string.IsNullOrWhiteSpace(err))
                                    {
                                        try { _app.StatusBarText = $"[Gesture {slot.DisplayLabel}] {err}"; } catch { }
                                    }
                                }
                            }
                        });
                    }
                    else
                    {
                        // User performed a normal short click without dragging -> replay native click cleanly!
                        ReplayNativeClick(mode);
                    }

                    return (IntPtr)1;
                }
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !IsCustomizerOpen && (_profile.EnableSKeyBar || _profile.EnableCustomKeyboardShortcuts))
        {
            int msg = wParam.ToInt32();
            if (msg == WmKeyDown || msg == WmSysKeyDown)
            {
                if (IsInventorMainWindowForeground() && !IsTextInputFocused())
                {
                    KbdLlHookStruct k = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                    if (k.dwExtraInfo == SyntheticTag)
                        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);

                    Keys key = (Keys)k.vkCode;
                    if (!IsModifierKey(key))
                    {
                        bool altDown = ((k.flags & 0x20) != 0) || IsAltDown();
                        string combo = BuildKeyComboString(key, IsCtrlDown(), IsShiftDown(), altDown);

                        // 1. Check SolidWorks S-Key Quick Bar trigger
                        if (_profile.EnableSKeyBar &&
                            string.Equals(combo, _profile.SBarKey.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            BeginInvokeUi(ToggleSKeyQuickBar);
                            return (IntPtr)1;
                        }

                        // 2. Check Custom Keyboard Shortcuts
                        if (_profile.EnableCustomKeyboardShortcuts)
                        {
                            KeyboardShortcutBinding? match = _profile.KeyboardShortcuts.FirstOrDefault(b =>
                                string.Equals(b.KeyCombo.Trim(), combo, StringComparison.OrdinalIgnoreCase));

                            if (match is not null && !string.IsNullOrWhiteSpace(match.CommandInternalName))
                            {
                                string cmd = match.CommandInternalName;
                                string usedCombo = combo;
                                bool ctxSpecific = match.ContextSpecific;
                                GestureContext reqCtx = match.Context;

                                BeginInvokeUi(() =>
                                {
                                    if (!ctxSpecific || InventorCommandCatalog.DetectCurrentContext(_app) == reqCtx)
                                    {
                                        if (!InventorCommandCatalog.TryExecuteCommand(_app, cmd, out string? err) && !string.IsNullOrWhiteSpace(err))
                                        {
                                            try { _app.StatusBarText = $"[Shortcut {usedCombo}] {err}"; } catch { }
                                        }
                                    }
                                });
                                return (IntPtr)1;
                            }
                        }
                    }
                }
            }
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private void ToggleSKeyQuickBar()
    {
        try
        {
            if (_activeSBar is not null && !_activeSBar.IsDisposed && _activeSBar.Visible)
            {
                _activeSBar.Close();
                _activeSBar = null;
                return;
            }

            GestureContext ctx = InventorCommandCatalog.DetectCurrentContext(_app);
            Point cursor = Cursor.Position;
            _activeSBar = new SKeyQuickBarForm(_app, ctx, _profile, cursor);
            _activeSBar.FormClosed += (_, _) => _activeSBar = null;
            _activeSBar.Show();
            _activeSBar.Activate();
        }
        catch (Exception ex)
        {
            SuiteLogger.Warn($"S-Key Quick Bar error: {ex.Message}");
        }
    }

    private bool IsTriggerDown(int msg, uint mouseData) => _profile.TriggerMode switch
    {
        GestureTriggerMode.RightClickDrag => msg == WmRButtonDown && !IsCtrlDown() && !IsShiftDown() && !IsAltDown(),
        GestureTriggerMode.AltRightClickDrag => msg == WmRButtonDown && IsAltDown(),
        GestureTriggerMode.MiddleClickDrag => msg == WmMButtonDown && !IsCtrlDown() && !IsShiftDown(),
        GestureTriggerMode.XButton1Drag => msg == WmXButtonDown && ((mouseData >> 16) == XButton1),
        GestureTriggerMode.XButton2Drag => msg == WmXButtonDown && ((mouseData >> 16) == XButton2),
        _ => false
    };

    private bool IsTriggerUp(int msg, uint mouseData) => _profile.TriggerMode switch
    {
        GestureTriggerMode.RightClickDrag or GestureTriggerMode.AltRightClickDrag => msg == WmRButtonUp,
        GestureTriggerMode.MiddleClickDrag => msg == WmMButtonUp,
        GestureTriggerMode.XButton1Drag => msg == WmXButtonUp && ((mouseData >> 16) == XButton1),
        GestureTriggerMode.XButton2Drag => msg == WmXButtonUp && ((mouseData >> 16) == XButton2),
        _ => false
    };

    private static void ReplayNativeClick(GestureTriggerMode mode)
    {
        uint downFlag = mode switch
        {
            GestureTriggerMode.RightClickDrag or GestureTriggerMode.AltRightClickDrag => MouseEventFRightDown,
            GestureTriggerMode.MiddleClickDrag => MouseEventFMiddleDown,
            _ => 0
        };
        uint upFlag = mode switch
        {
            GestureTriggerMode.RightClickDrag or GestureTriggerMode.AltRightClickDrag => MouseEventFRightUp,
            GestureTriggerMode.MiddleClickDrag => MouseEventFMiddleUp,
            _ => 0
        };
        if (downFlag == 0) return;

        var inputs = new InputStruct[]
        {
            new() { type = InputMouse, mi = new MouseInputStruct { dwFlags = downFlag, dwExtraInfo = SyntheticTag } },
            new() { type = InputMouse, mi = new MouseInputStruct { dwFlags = upFlag, dwExtraInfo = SyntheticTag } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<InputStruct>());
    }

    private bool IsInventorMainWindowForeground()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg != _inventorMainHwnd) return false;
        if (IsIconic(fg)) return false;

        GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == 0 || fgPid != _inventorPid) return false;

        // If our own S-Key Quick Bar is currently visible, never intercept keys meant for its search box
        if (_activeSBar is not null && !_activeSBar.IsDisposed && _activeSBar.Visible)
            return false;

        return true;
    }

    private bool IsInventorGraphicsViewportUnderCursor(PointStruct pt)
    {
        if (!IsInventorMainWindowForeground()) return false;

        // Ignore clicks on top Ribbon / titlebar (~150px) so ribbon right-clicks remain 100% native
        if (GetWindowRect(_inventorMainHwnd, out RectStruct r))
        {
            if (pt.Y < r.Top + 145 || pt.Y > r.Bottom - 26) return false;
        }

        IntPtr hUnder = WindowFromPoint(pt);
        if (hUnder == IntPtr.Zero) return false;

        var sb = new StringBuilder(128);
        GetClassName(hUnder, sb, sb.Capacity);
        string cls = sb.ToString();

        // Never intercept on browser trees, toolbars, text boxes, buttons, or WPF ribbon panes
        if (cls.Contains("TreeView", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Edit", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Combo", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Button", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("ListBox", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("Toolbar", StringComparison.OrdinalIgnoreCase) ||
            cls.Contains("HwndWrapper", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Inventor graphics viewports are typically MFC AfxFrameOrView / Afx: / InventorView windows
        return cls.StartsWith("Afx", StringComparison.OrdinalIgnoreCase) ||
               cls.Contains("View", StringComparison.OrdinalIgnoreCase) ||
               cls.Contains("GL", StringComparison.OrdinalIgnoreCase) ||
               cls.Contains("Direct", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsTextInputFocused()
    {
        try
        {
            // Query thread 0 (actual global foreground thread) so keys in Notepad/other apps or modal dialogs are NEVER intercepted
            var gti = new GuiThreadInfo { cbSize = Marshal.SizeOf<GuiThreadInfo>() };
            if (!GetGUIThreadInfo(0, ref gti))
                return true;

            // Active window on the foreground thread MUST belong to Inventor.exe
            if (gti.hwndActive != IntPtr.Zero)
            {
                GetWindowThreadProcessId(gti.hwndActive, out uint activePid);
                if (activePid != _inventorPid)
                    return true;
            }

            // Any blinking text caret means the user is typing in a text/search/dimension input
            if (gti.hwndCaret != IntPtr.Zero)
                return true;

            if (gti.hwndFocus == IntPtr.Zero)
                return false;

            GetWindowThreadProcessId(gti.hwndFocus, out uint focusPid);
            if (focusPid != _inventorPid)
                return true;

            var sb = new StringBuilder(128);
            GetClassName(gti.hwndFocus, sb, sb.Capacity);
            string cls = sb.ToString();
            return cls.Contains("Edit", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Combo", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("RichEdit", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("TextBox", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Scintilla", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("HwndWrapper", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("Chrome", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("WebView", StringComparison.OrdinalIgnoreCase) ||
                   cls.Contains("DirectUI", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    private static bool IsCtrlDown() => (GetAsyncKeyState((int)Keys.ControlKey) & 0x8000) != 0;
    private static bool IsShiftDown() => (GetAsyncKeyState((int)Keys.ShiftKey) & 0x8000) != 0;
    private static bool IsAltDown() => (GetAsyncKeyState((int)Keys.Menu) & 0x8000) != 0;

    private static bool IsModifierKey(Keys k) =>
        k is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or
             Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey or
             Keys.Menu or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin;

    public static string BuildKeyComboString(Keys key, bool ctrl, bool shift, bool alt)
    {
        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (shift) parts.Add("Shift");
        if (alt) parts.Add("Alt");
        parts.Add(FormatKeyName(key));
        return string.Join("+", parts);
    }

    private static string FormatKeyName(Keys key)
    {
        if (key >= Keys.D0 && key <= Keys.D9) return ((char)('0' + (key - Keys.D0))).ToString();
        return key.ToString();
    }

    private void BeginInvokeUi(Action action)
    {
        try
        {
            if (!_uiInvoker.IsDisposed && _uiInvoker.IsHandleCreated)
            {
                _uiInvoker.BeginInvoke(action);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
        try { _activeSBar?.Close(); } catch { }
        try { _wheelOverlay.Dispose(); } catch { }
        try { _uiInvoker.Dispose(); } catch { }
    }
}
