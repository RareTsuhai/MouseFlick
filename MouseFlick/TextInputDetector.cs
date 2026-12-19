using System;
using System.Linq;
using System.Text;
using System.Windows.Automation;

namespace MouseFlick;

/// <summary>
/// Decides whether the foreground app is currently in a text-input state.
/// Fast Win32 checks first (caret / edit-like window classes), then a
/// UI Automation check for browsers and Electron apps. The UIA call can
/// be slow, so callers run this off the mouse-hook thread.
/// </summary>
public static class TextInputDetector
{
    private static readonly string[] EditClassFragments =
    {
        "Edit", "RichEdit", "Scintilla", "ConsoleWindowClass",
        "WindowsForms10.EDIT", "TextBox",
    };

    // Shell surfaces where a right-click means "context menu", never
    // text input. Checking these synchronously lets the click pass
    // through untouched instead of being swallowed, checked with
    // UI Automation, and replayed into Explorer's shell extensions,
    // which can stall for seconds and deadlock.
    private static readonly string[] ShellClassNames =
    {
        "CabinetWClass",        // Explorer window
        "Progman",              // desktop
        "WorkerW",              // desktop
        "Shell_TrayWnd",        // taskbar
        "Shell_SecondaryTrayWnd",
        "TrayNotifyWnd",
        "NotifyIconOverflowWindow",
        "#32768",               // context menu
        "SysListView32",        // Explorer file list
        "SysTreeView32",        // Explorer navigation tree
        "DirectUIHWND",         // Explorer file list (newer)
    };

    /// <summary>
    /// Fast synchronous check, safe inside the mouse hook: only the
    /// foreground window's class name is read. Explorer's rename box
    /// and address bar are child edit controls of a CabinetWClass
    /// window, so those would also pass through; that trade-off is
    /// accepted to keep the hook callback minimal.
    /// </summary>
    public static bool IsClearlyNotTextInput(int cursorX = 0, int cursorY = 0)
    {
        try
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != IntPtr.Zero &&
                ShellClassNames.Contains(ClassNameOf(foreground)))
                return true;

            // The window under the cursor matters too: right-clicking
            // the tray icon while a text app is foreground must pass
            // through, or every click is swallowed, checked, and
            // replayed into the tray menu. Rapid clicks pile up
            // detection work and stall the process.
            var underCursor = NativeMethods.WindowFromPoint(
                new NativeMethods.POINT { X = cursorX, Y = cursorY });
            return underCursor != IntPtr.Zero &&
                   ShellClassNames.Contains(ClassNameOf(underCursor));
        }
        catch
        {
            return false;
        }
    }

    private static string ClassNameOf(IntPtr window)
    {
        if (window == IntPtr.Zero)
            return string.Empty;
        var className = new StringBuilder(256);
        NativeMethods.GetClassName(window, className, className.Capacity);
        return className.ToString();
    }

    public static bool IsTextInputFocused()
    {
        // Browsers/Electron report a Win32 caret even on plain
        // pages, so for those the fast check cannot be trusted;
        // UI Automation decides. Everywhere else the fast check
        // is enough and UIA is skipped.
        try
        {
            if (NeedsUiaCheck())
                return HasUiaTextFocus();
        }
        catch
        {
            // Fall through to the fast check.
        }

        try
        {
            return HasCaretOrEditFocus();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Fast Win32-only text-focus check, safe in the hook.</summary>
    public static bool HasCaretOrEditFocusFast()
    {
        try
        {
            return HasCaretOrEditFocus();
        }
        catch
        {
            return false;
        }
    }

    private static bool HasCaretOrEditFocus()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;

        var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var info = new NativeMethods.GUITHREADINFO
        {
            Size = (uint)System.Runtime.InteropServices.Marshal
                .SizeOf<NativeMethods.GUITHREADINFO>(),
        };

        if (!NativeMethods.GetGUIThreadInfo(threadId, ref info))
            return false;

        if (info.CaretWindow != IntPtr.Zero)
            return true;

        var focus = info.FocusWindow;
        if (focus == IntPtr.Zero)
            return false;

        var className = new StringBuilder(256);
        NativeMethods.GetClassName(focus, className, className.Capacity);
        var name = className.ToString();

        return EditClassFragments.Any(fragment =>
            name.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    // Apps whose text fields are invisible to the fast Win32 check
    // and need UI Automation: browsers and Electron/UWP apps.
    // Everywhere else, no caret/edit focus means no text input,
    // and the expensive UIA check is skipped entirely.
    private static readonly string[] UiaClassFragments =
    {
        "Chrome", "Mozilla", "Electron", "Cef", "WebView",
        "ApplicationFrame", "Windows.UI.Core",
    };

    private static bool NeedsUiaCheck()
    {
        try
        {
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground == IntPtr.Zero)
                return false;

            var threadId = NativeMethods.GetWindowThreadProcessId(foreground, out _);
            var info = new NativeMethods.GUITHREADINFO
            {
                Size = (uint)System.Runtime.InteropServices.Marshal
                    .SizeOf<NativeMethods.GUITHREADINFO>(),
            };
            NativeMethods.GetGUIThreadInfo(threadId, ref info);

            var names = ClassNameOf(foreground) + "|" + ClassNameOf(info.FocusWindow);
            return UiaClassFragments.Any(fragment =>
                names.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static int _uiaInFlight;

    private static bool HasUiaTextFocus()
    {
        // Only one UIA check at a time. Rapid right-clicks must not
        // pile up UI Automation calls; extra checks answer "no"
        // immediately instead of queueing behind a slow one.
        if (System.Threading.Interlocked.Exchange(ref _uiaInFlight, 1) == 1)
            return false;

        try
        {
            return HasUiaTextFocusCore();
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _uiaInFlight, 0);
        }
    }

    private static bool HasUiaTextFocusCore()
    {
        var element = AutomationElement.FocusedElement;
        if (element is null)
            return false;

        var controlType = element.Current.ControlType;
        var hasValue = element.TryGetCurrentPattern(
            ValuePattern.Pattern, out var valuePatternObj) &&
            valuePatternObj is ValuePattern;
        var isReadOnly = hasValue &&
            ((ValuePattern)valuePatternObj!).Current.IsReadOnly;

        // A plain web page reports as a Document too; only count
        // documents that are actually editable (contenteditable),
        // which expose a writable Value pattern.
        var isTextControl =
            controlType == ControlType.Edit ||
            controlType == ControlType.ComboBox ||
            (controlType == ControlType.Document && hasValue && !isReadOnly);

        if (!isTextControl || isReadOnly)
            return false;

        return element.Current.IsEnabled;
    }
}
