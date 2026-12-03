using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using RbiDictate.Core.Settings;
using static RbiDictate.App.Native.NativeMethods;

namespace RbiDictate.App.Output;

/// <summary>
/// Puts text into whatever app has keyboard focus. Must be called on the UI (STA) thread because it uses the clipboard.
/// </summary>
internal static class TextInserter
{
    private const ushort VK_CONTROL = 0x11, VK_V = 0x56;
    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C]; // Shift, Ctrl, Alt, LWin, RWin

    public static async Task InsertAsync(string text, InsertMode mode)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // If the user is still holding Ctrl/Win/Alt (e.g. just ended hands-free with the hotkey),
        // our Ctrl+V would become Ctrl+Win+V. Wait briefly for them to let go.
        for (var i = 0; i < 40 && AnyModifierDown(); i++)
        {
            await Task.Delay(25);
        }

        if (mode == InsertMode.Type)
        {
            TypeUnicode(text);
            return;
        }

        await PasteAsync(text);
    }

    private static async Task PasteAsync(string text)
    {
        var saved = SaveClipboard();

        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        // Keep dictated text out of Windows clipboard history (Win+V) and cloud clipboard sync.
        data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[4]));
        data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
        data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));

        if (!TrySetClipboard(data))
        {
            // Another app has the clipboard locked; typing still works.
            TypeUnicode(text);
            return;
        }

        SendKeys([(VK_CONTROL, false), (VK_V, false), (VK_V, true), (VK_CONTROL, true)]);

        // Give the target app time to read the clipboard before we put the old contents back.
        await Task.Delay(250);

        if (saved is not null)
        {
            TrySetClipboard(saved);
        }
    }

    private static DataObject? SaveClipboard()
    {
        try
        {
            var current = Clipboard.GetDataObject();
            if (current is null)
            {
                return null;
            }
            var copy = new DataObject();
            var any = false;
            foreach (var format in current.GetFormats(autoConvert: false))
            {
                try
                {
                    var value = current.GetData(format, autoConvert: false);
                    if (value is not null)
                    {
                        copy.SetData(format, value);
                        any = true;
                    }
                }
                catch (Exception)
                {
                    // Some formats (delayed rendering, private app formats) can't be read back; skip them.
                }
            }
            return any ? copy : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool TrySetClipboard(IDataObject data)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(30);
            }
            catch (ExternalException)
            {
                Thread.Sleep(30);
            }
            catch (Exception)
            {
                return false; // e.g. a saved format that can't be put back
            }
        }
        return false;
    }

    private static void TypeUnicode(string text)
    {
        text = text.Replace("\r\n", "\n");
        var inputs = new List<INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            if (ch == '\n')
            {
                // Enter as a real key press so editors insert a line break.
                inputs.Add(Key(0x0D, false));
                inputs.Add(Key(0x0D, true));
                continue;
            }
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } });
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } });
        }
        SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
    }

    private static void SendKeys((ushort Vk, bool Up)[] keys)
    {
        var inputs = keys.Select(k => Key(k.Vk, k.Up)).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = up ? KEYEVENTF_KEYUP : 0 } },
    };

    private static bool AnyModifierDown() => Modifiers.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
}
