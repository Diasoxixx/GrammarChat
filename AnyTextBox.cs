using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace GrammarChat;

/// <summary>
/// Grammar checks for any text box you are typing in, other than the chat bar and the messenger windows:
/// text boxes in other plugins (AetherLove, Aetherphone, any plugin) and the game's own boxes
/// (party finder comment, mail, search info...). Press Ctrl+G in the box. Nothing is sent for you.
/// <para>
/// Plugin boxes are handled the way you would do it by hand, with real key presses: Ctrl+A and Ctrl+C to read the box
/// through the clipboard, and later Ctrl+A and Ctrl+V to put a suggestion in. Your clipboard is put back each time.
/// This works the same whichever plugin drew the box. Game boxes are read and written through the game's own text box.
/// </para>
/// </summary>
public sealed partial class Plugin
{
    private enum BoxKind { Plugin, Game }

    /// <summary>The suggestions for one box, and where to draw them.</summary>
    /// <param name="IsReply">A drafted reply. Asking for it takes you out of the box, so it stays until you use or close it.</param>
    private sealed record ExternalPopup(
        BoxKind Kind, NativeBox? Native, string WindowKey, string Window, string Original, string Prefix,
        Vector2 Pos, Vector2 Size, IReadOnlyList<string> Options, string Status, uint InputId = 0, uint InputWindowId = 0,
        bool Teaches = false, bool IsReply = false);

    /// <summary>One trip to a plugin's box: read its text for a check, or put a suggestion in.</summary>
    private sealed class BoxJob
    {
        public bool Apply;
        public string Text = "";
        public string Expected = "";
        public ushort ReleaseKey;
        public string WindowKey = "";
        public Vector2 Pos;
        public Vector2 Size;
        public int Step;
        public long Deadline;
        public int NotBeforeFrame;
        public uint InputId;
        public uint InputWindowId;
        /// <summary>Started by a click on the popup, which took the focus out of the box and gave it back.</summary>
        public bool Clicked;
        /// <summary>The clipboard's change counter before Ctrl+C, to notice when the copy has landed.</summary>
        public uint Sequence;
        public bool CopyRetried;
        public bool Saved;
        public string? SavedClipboard;
    }

    /// <summary>Text waiting to go on the clipboard (put back after reading a box, or handed over to paste by hand).</summary>
    private sealed record ClipboardWrite(string Text, long NotBefore, long GiveUpAt);

    private ClipboardWrite? clipboardWrite;
    private volatile int popupGeneration;
    private readonly bool[] typingKeyWasDown = new bool[256];

    /// <summary>A short note shown for a few seconds. Its end frame is set when it is first drawn, so it can be made on any thread.</summary>
    private sealed record Toast(string Text, Vector2 Pos, Vector2 Size, BoxKind Kind, int Frames);

    private ExternalPopup? externalPopup;
    private volatile bool externalActive;
    private bool externalPopupHot;
    private int popupAwayFrames;
    private volatile bool externalBusy;
    private CancellationTokenSource? externalCancel;
    private BoxJob? boxJob;
    private Toast? toast;
    private Toast? toastShown;
    private int toastUntil;

    /// <summary>The last text box you typed in, for the settings to show.</summary>
    private volatile string detectedBox = "";

    /// <summary>The window that has the keyboard focus (where the box you type in is): its full name, place and size.</summary>
    private static unsafe (string Name, Vector2 Pos, Vector2 Size) FocusedWindow()
    {
        var context = ImGui.GetCurrentContext();
        if (context.IsNull) return ("", ImGui.GetMousePos(), Vector2.Zero);
        var window = context.NavWindow;
        if (window.IsNull) return ("", ImGui.GetMousePos(), Vector2.Zero);
        var root = window.RootWindow.IsNull ? window : window.RootWindow;
        return (Marshal.PtrToStringUTF8((nint)root.Name) ?? "", root.Pos, root.Size);
    }

    /// <summary>"Aetherphone, AetherLove" style lists of window names.</summary>
    private static IEnumerable<string> NameList(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private bool IsSupportedWindow(string name)
    {
        if (NameList(config.ExternalIgnore).Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase))) return false;
        var only = NameList(config.ExternalFilter).ToList();
        return only.Count == 0 || only.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A window's name as you see it: ImGui hides everything from "##" on.</summary>
    private static string VisibleName(string window)
    {
        var cut = window.IndexOf("##", StringComparison.Ordinal);
        var name = (cut >= 0 ? window[..cut] : window).Trim();
        return name.Length > 0 ? name : "a plugin window";
    }

    private void DrawExternal()
    {
        var now = Environment.TickCount64;
        var io = ImGui.GetIO();
        var (window, pos, size) = FocusedWindow();

        // ImGui itself says whether you are typing in one of its boxes. Our own windows have their own shortcuts.
        var typing = config.ExternalInput && io.WantTextInput && !messengerInputActive
                     && !window.Contains("GrammarChat", StringComparison.OrdinalIgnoreCase);
        var allowed = typing && IsSupportedWindow(window);
        externalActive = allowed || boxJob != null;
        if (typing) detectedBox = $"plugin window \"{VisibleName(window)}\"" + (allowed ? "" : " (skipped by your window names)");

        // Put the suggestions away once you leave the box for good, or type in another window.
        // Clicking the suggestions themselves is fine.
        if (externalPopup is { Kind: BoxKind.Plugin } open && boxJob == null && !externalBusy && !externalPopupHot && !open.IsReply)
        {
            if (!io.WantTextInput)
            {
                if (++popupAwayFrames > 20) externalPopup = null;
            }
            else
            {
                popupAwayFrames = 0;
                if (window != open.WindowKey) externalPopup = null;
                else if (pos != open.Pos || size != open.Size) externalPopup = open with { Pos = pos, Size = size };
            }
        }

        // Typing in the box after the check makes the suggestions out of date, so they go away.
        var typed = TypedSomething();
        if (typed && externalPopup is { Kind: BoxKind.Plugin, IsReply: false } stale && boxJob == null && io.WantTextInput && window == stale.WindowKey)
        {
            popupGeneration++; // A check still running for the old text won't bring them back.
            externalCancel?.Cancel(); // And it stops, so the next check can start right away.
            externalPopup = null;
        }

        if (clipboardWrite is { } write && now >= write.NotBefore)
        {
            if (WinClipboard.TrySetText(write.Text) || now > write.GiveUpAt) clipboardWrite = null;
        }

        if (boxJob is { } job) StepBoxJob(job, now);
        if (config.CapitalizeFirstLetter) CapitalizeStep(allowed && boxJob == null);

        if (allowed && checkNow && boxJob == null && !externalBusy)
        {
            var (inputId, inputWindowId) = ActiveBox();
            boxJob = new BoxJob
            {
                ReleaseKey = (ushort)config.Hotkeys.Check.Key, WindowKey = window, Pos = pos, Size = size, Deadline = now + 2000,
                InputId = inputId, InputWindowId = inputWindowId,
            };
            externalPopup = new ExternalPopup(BoxKind.Plugin, null, window, VisibleName(window), "", "", pos, size, [], "Reading the box...",
                inputId, inputWindowId);
        }

        if (allowed && drawKeys.Pressed(HotkeyAction.Reply)) { if (TypingBox(window, pos, size) is { } replyBox) StartOtherReply(replyBox); }

        // The suggestion shortcuts (Ctrl+1 to Ctrl+5 unless you changed them) put a suggestion in.
        var pick = drawKeys.PickPressed();
        if (pick >= 0 && externalPopup is { } popup && (popup.Kind == BoxKind.Game || allowed) && pick < popup.Options.Count)
            UseOption(popup, popup.Options[pick], (ushort)config.Hotkeys.Pick(pick).Key);

        DrawExternalPopup();
        DrawOtherAsk();
        StepReplyButton(allowed, window, pos, size);
        DrawToast();
    }

    // ---- Plugin boxes: the key press round trip ------------------------------------------------------------------

    /// <summary>Keys that type or delete text. Watched so suggestions go away once you change the text yourself.</summary>
    private static readonly int[] TypingKeys =
        [0x08, 0x0D, 0x20, 0x2E, .. Enumerable.Range(0x30, 10), .. Enumerable.Range(0x41, 26), .. Enumerable.Range(0x60, 16),
         .. Enumerable.Range(0xBA, 7), .. Enumerable.Range(0xDB, 5), 0xE2];

    /// <summary>True when a key that changes text went down this frame (Ctrl+V and Ctrl+X count, other Ctrl shortcuts don't).</summary>
    private bool TypedSomething()
    {
        var ctrl = KeyDown(Keys.Control) || KeyDown(0x12);
        var typed = false;
        foreach (var key in TypingKeys)
        {
            var down = KeyDown(key);
            if (down && !typingKeyWasDown[key] && (!ctrl || key is 0x56 or 0x58)) typed = true;
            typingKeyWasDown[key] = down;
        }

        return typed;
    }

    /// <summary>
    /// Reading (Ctrl+G): wait until you let go of the keys, then Ctrl+A and Ctrl+C. When the clipboard's change counter moves,
    /// read the text, drop the selection, and put your clipboard back a moment later.
    /// Putting a suggestion in (click or Ctrl+1 to 5): Ctrl+A, then the suggestion is typed into the box through ImGui's
    /// own typing input. The clipboard isn't touched, so another program holding it can't get in the way.
    /// </summary>
    private void StepBoxJob(BoxJob job, long now)
    {
        var frame = ImGui.GetFrameCount();
        switch (job.Step)
        {
            case 0:
                // Wait for your keys and mouse button to be up, and after a click, for the box to be active again.
                if (frame < job.NotBeforeFrame || KeyDown(0x01) || KeyDown(Keys.Control) || KeyDown(Hotkeys.ShiftKey) || KeyDown(Hotkeys.AltKey)
                    || (job.ReleaseKey != 0 && KeyDown(job.ReleaseKey)))
                {
                    if (now > job.Deadline) EndJob(job, "Let go of the keys, then try again.");
                    return;
                }

                if (!ImGui.GetIO().WantTextInput || !GameFocused())
                {
                    if (job.Clicked)
                    {
                        // The box couldn't be made active again: hand the text over by clipboard instead.
                        clipboardWrite = new ClipboardWrite(job.Text, now, now + 2000);
                        EndJob(job, "Couldn't get back into the box, so it was copied. Click the box, then Ctrl+A and Ctrl+V.");
                    }
                    else
                    {
                        EndJob(job, "Click into the box first.");
                    }

                    return;
                }

                if (job.Apply)
                {
                    if (!Keys.CtrlPress(Keys.A)) { EndJob(job, "Windows did not take the key presses."); return; }
                    job.Step = 10;
                    job.NotBeforeFrame = frame + 3;
                    job.Deadline = now + 60;
                    return;
                }

                // A clipboard write still waiting (putting back your clipboard from last time) would look like the copy landing.
                if (clipboardWrite != null)
                {
                    if (now > job.Deadline) EndJob(job, "The clipboard is busy (another program is using it). Try again.");
                    return;
                }

                // Keep what you had on the clipboard, to put it back afterwards. Busy: try again next frame.
                if (!job.Saved)
                {
                    if (!WinClipboard.TryGetText(out var saved))
                    {
                        if (now > job.Deadline) EndJob(job, "The clipboard is busy (another program is using it). Try again.");
                        return;
                    }

                    job.SavedClipboard = saved;
                    job.Saved = true;
                }

                StartCopy(job, now);
                return;

            case 1:
                // Waiting for Ctrl+C to land on the clipboard.
                if (WinClipboard.Sequence == job.Sequence)
                {
                    if (now <= job.Deadline) return;
                    if (!job.CopyRetried)
                    {
                        // The copy can fail if another program held the clipboard at that moment. Once more.
                        job.CopyRetried = true;
                        StartCopy(job, now);
                        return;
                    }

                    Keys.CtrlPress(Keys.End);
                    EndJob(job, $"Couldn't read the box. Password boxes can't be read; otherwise try {KeyLabel(HotkeyAction.Check)} again.");
                    return;
                }

                if (!WinClipboard.TryGetText(out var clip))
                {
                    if (now > job.Deadline + 1500) { Keys.CtrlPress(Keys.End); EndJob(job, "The clipboard is busy (another program is using it). Try again."); }
                    return;
                }

                // Drop the selection, so your next key press doesn't replace everything, and put your clipboard back soon.
                Keys.CtrlPress(Keys.End);
                if (job.SavedClipboard != null) clipboardWrite = new ClipboardWrite(job.SavedClipboard, now + 250, now + 3000);
                boxJob = null;
                var text = BoxText.FromBox(clip ?? "", job.WindowKey, config.ExternalLineBreaks);
                StartBoxCheck(new ExternalPopup(BoxKind.Plugin, null, job.WindowKey, VisibleName(job.WindowKey), text, "",
                    job.Pos, job.Size, [], "", job.InputId, job.InputWindowId));
                return;

            case 10:
                // Ctrl+A has gone through and Ctrl is up again (ImGui ignores typing while Ctrl is held): type the suggestion.
                if (frame < job.NotBeforeFrame || now < job.Deadline || ImGui.GetIO().KeyCtrl)
                {
                    if (now > job.Deadline + 1500) EndJob(job, "Let go of Ctrl, then try again.");
                    return;
                }

                if (!ImGui.GetIO().WantTextInput)
                {
                    clipboardWrite = new ClipboardWrite(job.Text, now, now + 2000);
                    EndJob(job, "The box lost its focus, so the suggestion was copied instead. Click the box, then Ctrl+A and Ctrl+V.");
                    return;
                }

                var io = ImGui.GetIO();
                foreach (var rune in job.Text.EnumerateRunes()) io.AddInputCharacter(rune);
                job.Step = 11;
                job.NotBeforeFrame = frame + 3;
                return;

            case 11:
                if (frame < job.NotBeforeFrame) return;
                externalPopup = null;
                EndJob(job, "Done.");
                return;
        }
    }

    /// <summary>Ctrl+A and Ctrl+C, noting the clipboard's change counter first so the copy can be noticed when it lands.</summary>
    private void StartCopy(BoxJob job, long now)
    {
        job.Sequence = WinClipboard.Sequence;
        if (!Keys.CtrlPress(Keys.A, Keys.C))
        {
            EndJob(job, "Windows did not take the key presses.");
            return;
        }

        job.Step = 1;
        job.Deadline = now + 700;
    }

    private void EndJob(BoxJob job, string message)
    {
        boxJob = null;
        // A popup still waiting for the box's text goes away with the job.
        if (!job.Apply && externalPopup is { Kind: BoxKind.Plugin, Options.Count: 0 } waiting && waiting.Original.Length == 0) externalPopup = null;
        if (job.Apply && externalPopup is { } open) externalPopup = open with { Status = message };
        toast = new Toast(message, job.Pos, job.Size, BoxKind.Plugin, 240);
    }

    // ---- Capital first letter in plugin boxes ---------------------------------------------------------------------

    private uint capitalBox;
    private string capitalText = "";
    private string? capitalExpect;
    private int capitalSentFrame = -1000;
    private string capitalFixed = "";
    private int capitalFixedFrame = -1000;
    private bool capitalSkipNext;

    /// <summary>
    /// "Capitalize the first letter I type", for other plugins' boxes. Watches the text of the box you type in (ImGui's own
    /// copy of it, read only) and, when the message starts with a lowercase letter you just typed, swaps it for the capital:
    /// a Backspace and the capital, both through ImGui's own input queue, so they reach the box in that order.
    /// Backspace right after the fix keeps your lowercase letter for that message.
    /// </summary>
    private unsafe void CapitalizeStep(bool active)
    {
        if (!active)
        {
            capitalBox = 0;
            capitalExpect = null;
            return;
        }

        var context = ImGui.GetCurrentContext();
        if (context.IsNull || context.ActiveId == 0) return;
        var id = context.ActiveId;
        var state = ImGuiP.GetInputTextState(id);
        if (state.IsNull || state.ID != id || !state.TextAIsValid || state.TextA.Data == null) return;
        if ((state.Flags & (ImGuiInputTextFlags.Password | ImGuiInputTextFlags.ReadOnly)) != 0) return;

        var length = Math.Clamp(state.CurLenA, 0, 2000);
        var text = Encoding.UTF8.GetString((byte*)state.TextA.Data, length);
        if (id != capitalBox)
        {
            // A different box: just note what it holds.
            capitalBox = id;
            capitalText = text;
            capitalExpect = null;
            capitalSkipNext = false;
            return;
        }

        if (text == capitalText) return;
        var before = capitalText;
        capitalText = text;
        var frame = ImGui.GetFrameCount();

        // Our own fix arriving: the Backspace, then the capital.
        if (capitalExpect != null)
        {
            if (text == capitalExpect)
            {
                capitalFixed = text;
                capitalFixedFrame = frame;
                capitalExpect = null;
                return;
            }

            if (frame - capitalSentFrame < 10) return;
            capitalExpect = null;
        }

        // Backspace straight after a fix: you wanted the small letter, so the next one is left alone.
        if (frame - capitalFixedFrame < 120 && before == capitalFixed && capitalFixed.Length > 0 && text == capitalFixed[..^1])
        {
            capitalFixedFrame = -1000;
            capitalSkipNext = true;
            return;
        }

        if (KeyDown(Keys.Control) || KeyDown(0x12)) return;
        if (Grammar.Split(text) is not { } parts || parts.Body.Length != 1 || !char.IsLower(parts.Body[0])) return;
        if (!text.EndsWith(parts.Body, StringComparison.Ordinal)) return;

        // Only a letter you just typed: one more character at the end, or everything replaced by it. Not one left after deleting.
        var grew = text.Length == before.Length + 1 && text.StartsWith(before, StringComparison.Ordinal);
        var replaced = !before.StartsWith(text, StringComparison.Ordinal);
        if (!grew && !replaced) return;
        if (capitalSkipNext)
        {
            capitalSkipNext = false;
            return;
        }

        var capital = char.ToUpperInvariant(parts.Body[0]);
        var io = ImGui.GetIO();
        io.AddKeyEvent(ImGuiKey.Backspace, true);
        io.AddKeyEvent(ImGuiKey.Backspace, false);
        io.AddInputCharacter(capital);
        capitalExpect = text[..^1] + capital;
        capitalSentFrame = frame;
    }

    // ---- Checking ------------------------------------------------------------------------------------------------

    /// <summary>Ctrl+G in one of the game's own boxes. Returns false when the box is the chat bar, or there is none.</summary>
    private bool CheckNativeBox()
    {
        if (!config.NativeInput) return false;
        var box = NativeInput.Focused();
        if (box == null || box.AddonName.StartsWith("ChatLog", StringComparison.OrdinalIgnoreCase)) return false;
        StartBoxCheck(new ExternalPopup(BoxKind.Game, box, box.AddonName, box.AddonName, box.Text, "", box.Pos, box.Size, [], ""));
        return true;
    }

    /// <summary>Called every frame on the game thread: notes the game box you are in, and drops its suggestions once its text changed.</summary>
    private void NativeStep()
    {
        var box = config.NativeInput ? NativeInput.Focused() : null;
        if (box != null) detectedBox = box.AddonName.StartsWith("ChatLog", StringComparison.OrdinalIgnoreCase) ? "the chat bar" : $"game window \"{box.AddonName}\"";

        if (externalPopup is not { Kind: BoxKind.Game, Native: { } native } open || externalBusy) return;
        if (!NativeInput.StillThere(native, GameGui) || NativeInput.ReadText(native) != open.Original) externalPopup = null;
    }

    private void StartBoxCheck(ExternalPopup seed)
    {
        if (externalBusy) return;
        if (Grammar.Split(seed.Original) is not { } parts || string.IsNullOrWhiteSpace(parts.Body))
        {
            externalPopup = null;
            toast = new Toast("Nothing to check here.", seed.Pos, seed.Size, seed.Kind, 180);
            return;
        }

        externalBusy = true;
        var generation = ++popupGeneration;
        var cancel = externalCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        externalPopup = seed with { Prefix = parts.Prefix, Status = "Checking..." };
        _ = Task.Run(async () =>
        {
            try
            {
                var checkedText = await CheckTextAsync(parts.Body, cancel.Token);
                if (generation != popupGeneration) return; // You changed the text while it was being checked.
                externalPopup = seed with
                {
                    Prefix = parts.Prefix,
                    Options = checkedText.Options,
                    Teaches = !checkedText.Correct,
                    Status = checkedText.Options.Count == 0 ? (checkedText.Note.Length > 0 ? checkedText.Note : "No problems found.")
                        : PickHint() + (checkedText.Note.Length > 0 ? " " + checkedText.Note : ""),
                };
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // You changed the text, or the plugin is closing.
            }
            catch (Exception e)
            {
                Log.Warning(e, "Grammar check failed");
                if (generation != popupGeneration) return;
                externalPopup = seed with { Prefix = parts.Prefix, Status = $"Check failed: {e.Message}" };
            }
            finally
            {
                externalBusy = false;
            }
        });
    }

    /// <summary>Text with line breaks is checked as a whole and keeps its lines.</summary>
    private Task<Result> CheckTextAsync(string body, CancellationToken token) =>
        !config.UseAi ? Grammar.CheckAsync(http, config, body, token)
        : body.Contains('\n') ? Ai.CheckMultilineAsync(http, config, body, token)
        : Ai.CheckAsync(http, config, body, token);

    // ---- Putting a suggestion in ---------------------------------------------------------------------------------

    /// <summary>The ImGui text box that is active right now, and its window, as ImGui numbers them. Zero when there is none.</summary>
    private static (uint Input, uint Window) ActiveBox()
    {
        var context = ImGui.GetCurrentContext();
        if (context.IsNull || context.ActiveId == 0 || context.ActiveIdWindow.IsNull) return (0, 0);
        return (context.ActiveId, context.ActiveIdWindow.ID);
    }

    /// <summary>
    /// Clicking the popup takes the focus out of the plugin's box. This gives it back, as if you clicked into the box again,
    /// so a suggestion can be pasted in. False when that box is gone (or another box was used since).
    /// </summary>
    private static bool RefocusBox(ExternalPopup popup)
    {
        if (popup.InputId == 0 || popup.InputWindowId == 0) return false;
        var window = ImGuiP.FindWindowByID(popup.InputWindowId);
        if (window.IsNull || ImGuiP.GetInputTextState(popup.InputId).IsNull) return false;
        ImGuiP.FocusWindow(window);
        ImGuiP.SetActiveID(popup.InputId, window);
        ImGuiP.SetFocusID(popup.InputId, window);
        return true;
    }

    /// <summary>A left click on a suggestion: back into the box, then the same select-all-and-paste as Ctrl+1 to 5.</summary>
    private void InsertByClick(ExternalPopup popup, string option)
    {
        if (boxJob != null) return;
        if (!RefocusBox(popup))
        {
            clipboardWrite = new ClipboardWrite(popup.Prefix + option, Environment.TickCount64, Environment.TickCount64 + 2000);
            externalPopup = popup with { Status = "Couldn't get back into the box, so it was copied. Click the box, then Ctrl+A and Ctrl+V." };
            return;
        }

        UseOption(popup, option, 0);
        if (boxJob is not { } job) return;
        job.Clicked = true;
        job.NotBeforeFrame = ImGui.GetFrameCount() + 3;
    }

    private void UseOption(ExternalPopup popup, string option, ushort releaseKey)
    {
        var text = popup.Prefix + option;
        if (popup.Kind == BoxKind.Game)
        {
            if (popup.Native is { MaxLength: > 0 } box && text.Length > box.MaxLength)
            {
                externalPopup = popup with { Status = "That one is too long for this box." };
                return;
            }

            ApplyNative(popup, text);
            CountTaken();
            return;
        }

        if (boxJob != null) return;
        boxJob = new BoxJob
        {
            Apply = true, Text = text, Expected = popup.Original, ReleaseKey = releaseKey,
            WindowKey = popup.WindowKey, Pos = popup.Pos, Size = popup.Size, Deadline = Environment.TickCount64 + 2000,
        };
        externalPopup = popup with { Status = "Putting it in..." };
        CountTaken();

        void CountTaken()
        {
            if (popup.Teaches) NoteMistakes(popup.Original[Math.Min(popup.Prefix.Length, popup.Original.Length)..], option);
        }
    }

    /// <summary>The game keeps its own copy of a box's text while it has focus, so the focus is dropped first.</summary>
    private unsafe void ApplyNative(ExternalPopup popup, string text)
    {
        externalPopup = null;
        externalPopupHot = false;
        if (popup.Native is not { } box) return;
        _ = Framework.RunOnFrameworkThread(() =>
        {
            if (!NativeInput.StillThere(box, GameGui)) { ShowToast("That window was closed.", popup); return; }
            if (NativeInput.ReadText(box) != popup.Original) { ShowToast($"The text changed. Press {KeyLabel(HotkeyAction.Check)} again.", popup); return; }
            AtkStage.Instance()->ClearFocus();
            _ = Framework.RunOnTick(() =>
            {
                if (!NativeInput.StillThere(box, GameGui)) return;
                NativeInput.Write(box, text);
                ShowToast("Done. Click the box to keep typing.", popup);
            }, delayTicks: 2);
        });
    }

    private void ShowToast(string text, ExternalPopup popup) => toast = new Toast(text, popup.Pos, popup.Size, popup.Kind, 240);

    // ---- Drawing -------------------------------------------------------------------------------------------------

    /// <summary>
    /// Plugin boxes: beside the window, so it never covers the box (left of it when there is no room on the right).
    /// Game boxes: just above the box.
    /// </summary>
    private static (Vector2 Pos, Vector2 Pivot) PopupPlace(BoxKind kind, Vector2 pos, Vector2 size)
    {
        if (kind == BoxKind.Game) return (new Vector2(pos.X, pos.Y - 6), new Vector2(0, 1));
        var display = ImGui.GetIO().DisplaySize;
        var bottom = Math.Clamp(pos.Y + size.Y, 120, Math.Max(120, display.Y - 8));
        if (pos.X + size.X + 380 <= display.X) return (new Vector2(pos.X + size.X + 8, bottom), new Vector2(0, 1));
        if (pos.X - 8 >= 380) return (new Vector2(pos.X - 8, bottom), new Vector2(1, 1));
        return (new Vector2(Math.Max(8, pos.X), Math.Max(120, pos.Y - 8)), new Vector2(0, 1));
    }

    private const ImGuiWindowFlags PopupFlags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize |
                                                ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings |
                                                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav;

    private float externalPopupHeight;
    private bool externalReviewOpen;
    private int externalReviewIndex;
    private DiffReview? externalReview;

    private void DrawExternalPopup()
    {
        if (externalPopup is not { } popup)
        {
            externalPopupHot = false;
            return;
        }

        var (pos, pivot) = PopupPlace(popup.Kind, popup.Pos, popup.Size);
        pos.Y = Math.Max(pos.Y, externalPopupHeight + 4f); // Its bottom sits there, so a tall one must not leave the top of the screen.
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always, pivot);
        ImGui.SetNextWindowSizeConstraints(new Vector2(220, 0), new Vector2(520, float.MaxValue));
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        if (ImGui.Begin("##GrammarChatExternal", PopupFlags))
        {
            externalPopupHot = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
                               || ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
            ImGui.TextUnformatted("GRAMMAR CHAT");
            ImGui.PopStyleColor();
            ImGui.SameLine();
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(Short(popup.Window));
            ImGui.PopStyleColor();
            if (popup.Status.Length > 0) Theme.Hint(popup.Status);

            for (var i = 0; i < popup.Options.Count; i++)
            {
                var option = popup.Options[i];
                if (WrappedChip($"##ext{i}", PickPrefix(i) + option, 480f))
                {
                    if (popup.Kind == BoxKind.Game) UseOption(popup, option, 0);
                    else InsertByClick(popup, option);
                }

            }

            if (popup.IsReply && Theme.Quiet("Close##extReply")) CloseReplyPopup();

            if (popup.Options.Count > 0 && config.ReviewChanges && !popup.IsReply)
            {
                if (Theme.Quiet(externalReviewOpen ? "Hide changes##extHide" : "Review changes##extShow", externalReviewOpen))
                {
                    externalReviewOpen = !externalReviewOpen;
                    externalReview = null;
                }

                if (externalReviewOpen)
                {
                    externalReviewIndex = DrawReviewPicker(externalReviewIndex, popup.Options.Count, "ext");
                    var body = popup.Original[Math.Min(popup.Prefix.Length, popup.Original.Length)..];
                    var review = ReviewFor(ref externalReview, body, popup.Options[Math.Clamp(externalReviewIndex, 0, popup.Options.Count - 1)]);
                    if (DrawDiff(review, "ext", 480f) is { } merged)
                    {
                        externalReviewOpen = false;
                        externalReview = null;
                        if (popup.Kind == BoxKind.Game) UseOption(popup, merged, 0);
                        else InsertByClick(popup, merged);
                    }
                }
            }

            externalPopupHeight = ImGui.GetWindowSize().Y;
            if (popup.Kind == BoxKind.Game && popup.Options.Count > 0) Theme.Hint("It takes the focus off the box; click the box again to keep typing.");
            Theme.InnerGlow(true, 8f);
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void DrawToast()
    {
        if (toast is not { } t) return;
        if (!ReferenceEquals(t, toastShown))
        {
            toastShown = t;
            toastUntil = ImGui.GetFrameCount() + t.Frames;
        }

        if (ImGui.GetFrameCount() > toastUntil || externalPopup is { Options.Count: > 0 })
        {
            toast = null;
            return;
        }

        var (pos, pivot) = PopupPlace(t.Kind, t.Pos, t.Size);
        ImGui.SetNextWindowPos(pos, ImGuiCond.Always, pivot);
        ImGui.SetNextWindowSizeConstraints(new Vector2(160, 0), new Vector2(420, float.MaxValue));
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        if (ImGui.Begin("##GrammarChatToast", PopupFlags | ImGuiWindowFlags.NoInputs))
        {
            ImGui.PushTextWrapPos(400f);
            ImGui.TextUnformatted(t.Text);
            ImGui.PopTextWrapPos();
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }
}
