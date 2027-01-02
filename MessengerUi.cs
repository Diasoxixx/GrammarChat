using System.Globalization;
using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrammarChat;

/// <summary>Drawing for the messenger: conversation windows or tabs, the message list and the message box.</summary>
public sealed partial class Plugin
{
    private const string ReplyPopup = "##replyAsk";
    private string newPlayer = "";
    private int newChannel;

    private void DrawMessenger()
    {
        messengerInputActive = false;
        if (!config.Messenger.Enabled) return;

        if (config.Messenger.Tabbed)
        {
            DrawMessengerTabs();
            return;
        }

        selectTab = null;
        var shown = 0;
        foreach (var convo in conversationOrder.ToArray())
        {
            if (!convo.Open) continue;
            DrawConversationWindow(convo, shown++);
        }
    }

    // ---- Windows ---------------------------------------------------------------------------------------------

    private void DrawConversationWindow(Conversation convo, int index)
    {
        var settings = config.Messenger;
        ImGui.SetNextWindowSize(new Vector2(380, 320), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(280, 200), new Vector2(float.MaxValue, float.MaxValue));
        var step = 30f * (index % 8);
        ImGui.SetNextWindowPos(new Vector2(120 + step, 140 + step), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(settings.Opacity);
        if (convo.FocusWindow) { ImGui.SetNextWindowFocus(); convo.FocusWindow = false; }

        using var theme = PushWindowStyle();
        // After you press Party in a tell's window, the same window shows party chat.
        var shown = PartyHost == convo ? GetConversation(PartyKey) : convo;
        var unread = shown == convo ? convo.Unread : convo.Unread + shown.Unread;
        var flash = settings.FlashOnUnread && unread > 0;
        if (flash) PushFlash();
        if (settings.Fade) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(convo.Alpha, 0.1f, 1f));
        var title = $"{shown.Title}{(unread > 0 ? $"  ({unread})" : "")}###GrammarChatIM_{convo.Key}";
        var keepOpen = true;
        // A new tell must never grab the keyboard from what you are doing.
        var visible = ImGui.Begin(title, ref keepOpen, ImGuiWindowFlags.NoFocusOnAppearing);
        if (flash) ImGui.PopStyleColor(2);

        if (visible)
        {
            if (settings.Fade) convo.Alpha = NextFade(convo.Alpha, unread > 0);
            if (convo.Channel == null) shown = DrawPartySwitch(convo, shown);
            DrawConversationBody(shown);
            if (!settings.XimStyle) Theme.InnerGlow(false);
        }

        ImGui.End();
        if (settings.Fade) ImGui.PopStyleVar();
        if (!keepOpen) CloseConversation(convo);
    }

    /// <summary>One window with a tab for each open conversation.</summary>
    private void DrawMessengerTabs()
    {
        var tabs = conversationOrder.Where(c => c.Open).ToArray();
        if (tabs.Length == 0) return;

        var settings = config.Messenger;
        ImGui.SetNextWindowSize(new Vector2(420, 360), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(300, 220), new Vector2(float.MaxValue, float.MaxValue));
        ImGui.SetNextWindowPos(new Vector2(120, 140), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowBgAlpha(settings.Opacity);

        var unread = tabs.Sum(c => c.Unread);
        if (tabs.Any(c => c.FocusWindow)) ImGui.SetNextWindowFocus();
        foreach (var c in tabs) c.FocusWindow = false;
        using var theme = PushWindowStyle();
        var flash = settings.FlashOnUnread && unread > 0;
        if (flash) PushFlash();
        if (settings.Fade) ImGui.PushStyleVar(ImGuiStyleVar.Alpha, Math.Clamp(tabsAlpha, 0.1f, 1f));
        var keepOpen = true;
        var visible = ImGui.Begin($"Messenger{(unread > 0 ? $"  ({unread})" : "")}###GrammarChatMessenger", ref keepOpen, ImGuiWindowFlags.NoFocusOnAppearing);
        if (flash) ImGui.PopStyleColor(2);

        if (visible)
        {
            if (settings.Fade) tabsAlpha = NextFade(tabsAlpha, unread > 0);
            if (ImGui.BeginTabBar("##imtabs", ImGuiTabBarFlags.AutoSelectNewTabs | ImGuiTabBarFlags.FittingPolicyScroll))
            {
                foreach (var convo in tabs)
                {
                    var keepTab = true;
                    var select = selectTab == convo.Key;
                    var label = $"{ShortName(convo.Title)}{(convo.Unread > 0 ? $" ({convo.Unread})" : "")}###tab{convo.Key}";
                    if (flash && convo.Unread > 0) ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
                    var drawn = ImGui.BeginTabItem(label, ref keepTab, select ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None);
                    if (flash && convo.Unread > 0) ImGui.PopStyleColor();
                    if (select) selectTab = null;
                    if (drawn)
                    {
                        activeTab = convo.Key;
                        // Once party chat has a tab, the tabs do the swapping.
                        if (convo.Channel == null && !tabs.Any(c => c.Key == PartyKey)
                            && ToolButton("##toParty", FontAwesomeIcon.Users, PartyLabel(), PartyTip, true)) SwapToParty(convo);
                        DrawConversationBody(convo);
                        ImGui.EndTabItem();
                    }

                    if (!keepTab) CloseConversation(convo);
                }

                ImGui.EndTabBar();
            }

            if (!settings.XimStyle) Theme.InnerGlow(false);
        }

        ImGui.End();
        if (settings.Fade) ImGui.PopStyleVar();
        // Closing the window closes every tab. New messages bring them back.
        if (!keepOpen) foreach (var convo in tabs) CloseConversation(convo);
    }

    private float tabsAlpha = 1f;

    /// <summary>The plain game-style window of XIV Instant Messenger, or this plugin's theme.</summary>
    private IDisposable? PushWindowStyle() => config.Messenger.XimStyle ? null : Theme.Push();

    /// <summary>
    /// Moves a window's opacity toward its bright or idle value. Call from inside the window.
    /// It is bright while focused, hovered (if that is on) or when something is unread.
    /// </summary>
    private float NextFade(float alpha, bool force)
    {
        var settings = config.Messenger;
        var min = Math.Clamp(settings.FadeMin, 0.1f, 1f);
        var max = Math.Clamp(settings.FadeMax, min, 1f);
        const ImGuiFocusedFlags focus = ImGuiFocusedFlags.RootAndChildWindows;
        var bright = force
                     || ImGui.IsWindowFocused(focus)
                     || (settings.BrightenOnHover && ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows | ImGuiHoveredFlags.AllowWhenBlockedByPopup));
        var step = Math.Max(0.005f, settings.FadeSpeed) * Math.Clamp(ImGui.GetIO().DeltaTime * 60f, 0.5f, 4f);
        return bright ? Math.Min(max, alpha + step) : Math.Max(min, alpha - step);
    }

    /// <summary>Pulses the title bar. Pop two colors after Begin.</summary>
    private static void PushFlash()
    {
        var pulse = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f);
        var color = Theme.Mix(new Vector4(0.10f, 0.05f, 0.16f, 1f), Theme.Magenta, 0.30f + 0.45f * pulse);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, color);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, color);
    }

    // ---- Swapping between a tell and party chat ----

    private const string PartyTip = "Swap to party chat";

    private static string CountLabel(string name, int unread) => unread > 0 ? $"{name} ({(unread > 99 ? "99+" : unread)})" : name;

    private string PartyLabel() => CountLabel("Party", conversations.TryGetValue(PartyKey, out var party) ? party.Unread : 0);

    /// <summary>Two buttons at the top of a tell's window: the person and party chat. Returns the one the window shows now.</summary>
    private Conversation DrawPartySwitch(Conversation tell, Conversation shown)
    {
        const float between = 5f;
        var inParty = shown != tell;
        var person = CountLabel(ShortName(tell.Title), tell.Unread);
        var party = PartyLabel();
        var wide = ToolWidth(person, true) + between + ToolWidth(party, true) <= ImGui.GetContentRegionAvail().X;

        if (ToolButton("##toTell", FontAwesomeIcon.User, person, $"Tells with {tell.Title}", wide, main: !inParty) && inParty) shown = SwapToTell(tell);
        if (!inParty) MarkChosen();
        ImGui.SameLine(0f, between);
        if (ToolButton("##toParty", FontAwesomeIcon.Users, party, inParty ? "Party chat" : PartyTip, wide, main: inParty) && !inParty) shown = SwapToParty(tell);
        if (inParty) MarkChosen();
        return shown;
    }

    /// <summary>A line under the button just drawn, so you can see who gets your message in either window style.</summary>
    private static void MarkChosen()
    {
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        ImGui.GetWindowDrawList().AddRectFilled(new Vector2(min.X + 4f, max.Y - 2f), new Vector2(max.X - 4f, max.Y), ImGui.GetColorU32(ImGuiCol.CheckMark), 1f, ImDrawFlags.None);
    }

    // ---- Window contents -------------------------------------------------------------------------------------

    private void DrawConversationBody(Conversation convo)
    {
        var settings = config.Messenger;
        if (!gameInactive && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
        {
            convo.FocusedAt = Environment.TickCount64;
            convo.Unread = 0;
        }

        var style = ImGui.GetStyle();
        var row = ImGui.GetFrameHeight() + style.ItemSpacing.Y;
        var valid = convo.Check.For == convo.Input;
        var options = valid ? convo.Check.Options.Count : 0;
        var status = convo.Status.Length > 0 ? convo.Status : valid ? convo.Check.Status : "";
        // The message row and two toolbar rows, plus whatever shows above them: suggestions, the draft and a status line.
        // Those wrap, so their height is worked out from their text.
        StepWarning(convo);
        var below = row * 3 + StatusHeight(status) + WarningHeight(convo);
        // The "Review changes" panel, while it is open.
        if (options > 0 && config.ReviewChanges && convo.ReviewOpen) below += row * ReviewRows;
        // A note you keep on this contact (edited in the history browser) shows above the messages.
        var note = NoteFor(convo.Key);
        if (note.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextUnformatted(Short(note));
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered()) Theme.Tip(note);
        }

        DrawFriendNudge(convo);
        DrawCatchUp(convo);

        // The message box grows downward as the text wraps, and the message list gives up that room.
        convo.InputHeight = InputHeightFor(convo);
        var extra = Math.Max(0f, convo.InputHeight - ImGui.GetFrameHeight());
        below += SuggestionsHeight(convo, options, below + extra);
        if (ImGui.BeginChild($"##messages{convo.Key}", new Vector2(0, -(below + 2f + extra)), !settings.XimStyle))
        {
            ImGui.SetWindowFontScale(settings.FontScale);
            convo.StickToBottom = convo.GoToEnd || ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 4f;
            convo.GoToEnd = false;
            DrawMessages(convo);
            // Not while you drag over text, or selecting upwards would keep jumping back down.
            var selecting = textSel.Dragging && textSel.Convo == convo;
            if ((convo.StickToBottom && !selecting) || convo.Messages.Count == 0) ImGui.SetScrollHereY(1f);
            if (ImGui.BeginPopupContextWindow($"##context{convo.Key}"))
            {
                DrawTextMenuItems(convo);
                if (ImGui.Selectable("Copy conversation")) CopyText(ConversationText(convo));
                if (ImGui.Selectable("Clear this window (the log is kept)")) { convo.Messages.Clear(); convo.Heights.Clear(); }
                if (CatchUpReady && convo.Messages.Count > 0 && ImGui.Selectable("Catch me up")) { convo.CatchUp = null; StartCatchUp(convo); }
                if (convo.Channel == null && ImGui.Selectable("Person card")) OpenCard(convo.Key);
                if (ImGui.Selectable("View all history")) OpenHistory(convo.Key);
                if (ImGui.Selectable(NoteFor(convo.Key).Length > 0 ? "Edit the note on this contact" : "Add a note to this contact")) OpenHistory(convo.Key);
                if (ImGui.Selectable(settings.Fade ? "Stop fading when idle" : "Fade when idle"))
                {
                    settings.Fade = !settings.Fade;
                    PluginInterface.SavePluginConfig(config);
                }

                if (ImGui.Selectable("Close")) CloseConversation(convo);
                ImGui.EndPopup();
            }
        }

        ImGui.EndChild();
        DrawMessageBox(convo, valid, status);
    }

    private const int MaxInputLines = 8;
    private const int ReviewRows = 5;

    // How wide each word is, so wrapping does not measure the same words again on every frame while you type.
    private static readonly Dictionary<string, float> wordWidths = new();
    private static float measuredFontSize;
    private static float measuredProbe;
    private const string FontProbe = "The quick brown fox 0123";

    private static float MeasureWord(ReadOnlySpan<byte> utf8)
    {
        var size = ImGui.GetFontSize();
        // The font can change without its size changing (while the game starts, or when Dalamud rebuilds its fonts).
        var probe = ImGui.CalcTextSize(FontProbe).X;
        if (size != measuredFontSize || probe != measuredProbe || wordWidths.Count > 4000)
        {
            wordWidths.Clear();
            measuredFontSize = size;
            measuredProbe = probe;
        }

        var word = Encoding.UTF8.GetString(utf8);
        if (!wordWidths.TryGetValue(word, out var width)) wordWidths[word] = width = ImGui.CalcTextSize(word).X;
        return width;
    }

    /// <summary>How wide the text in the message box can be before it has to wrap.</summary>
    private static float InputWrapWidth()
    {
        var style = ImGui.GetStyle();
        var send = ImGui.CalcTextSize("Send").X + style.FramePadding.X * 2 + 4f;
        var box = ImGui.GetContentRegionAvail().X - (send + style.ItemSpacing.X);
        // Leave room for the box's own padding, the scrollbar that shows once it is full, and a little slack.
        return box - style.FramePadding.X * 2 - style.ScrollbarSize - 2f;
    }

    /// <summary>The height of the message box for what is typed: one line, growing a line at a time as the text wraps.</summary>
    private float InputHeightFor(Conversation convo)
    {
        var oneLine = ImGui.GetFrameHeight();
        var width = InputWrapWidth();
        if (convo.Input.Length == 0 || width < 40f) return oneLine;

        var style = ImGui.GetStyle();
        var line = ImGui.GetTextLineHeight();
        var wrapped = SoftWrap.Reflow(convo.Input, width, ImGui.CalcTextSize(" ").X, MeasureWord);

        // The box may take a good part of the window, but never so much that the messages disappear.
        var room = (int)MathF.Floor((ImGui.GetContentRegionAvail().Y * 0.4f - style.FramePadding.Y * 2) / line);
        var lines = Math.Clamp(SoftWrap.CountLines(wrapped), 1, Math.Max(1, Math.Min(MaxInputLines, room)));
        return Math.Max(oneLine, lines * line + style.FramePadding.Y * 2);
    }

    /// <summary>"Review changes": your text next to a suggestion, with each change taken or left on its own.</summary>
    private void DrawReviewPanel(Conversation convo)
    {
        var key = convo.Key;
        if (!convo.ReviewOpen) return;

        var options = convo.Check.Options;
        var row = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.Y;
        if (!ImGui.BeginChild($"##review{key}", new Vector2(0, row * ReviewRows - 4f), true))
        {
            ImGui.EndChild();
            return;
        }

        convo.ReviewIndex = DrawReviewPicker(convo.ReviewIndex, options.Count, key);
        var review = ReviewFor(ref convo.Review, convo.Input, options[Math.Clamp(convo.ReviewIndex, 0, options.Count - 1)]);
        if (DrawDiff(review, key, ImGui.GetContentRegionAvail().X - 8f) is { } result)
        {
            TakeSuggestion(convo, result);
            convo.ReviewOpen = false;
            convo.Review = null;
        }

        ImGui.EndChild();
    }

    // ---- Suggestions above the message box: shown in full, wrapped to the window ----

    private const float ChipPadY = 5f;

    private static float ChipHeight(string text, float width) =>
        WrapText(text, width - ToolPad * 2, width - ToolPad * 2).Length * ImGui.GetTextLineHeight() + ChipPadY * 2;

    private IEnumerable<string> ChipTexts(Conversation convo, int options)
    {
        for (var i = 0; i < options; i++) yield return PickPrefix(i) + convo.Check.Options[i];
        if (convo.Draft is { } draft) yield return "Draft: " + draft;
    }

    /// <summary>The room suggestions take, and whether they need to scroll: they never push the messages out of the window.</summary>
    private (float Height, bool Scrolls) SuggestionsRoom(Conversation convo, int options, float width, float most)
    {
        var gap = ImGui.GetStyle().ItemSpacing.Y;
        var height = ChipTexts(convo, options).Sum(t => ChipHeight(t, width) + gap) - gap;
        return height <= most ? (Math.Max(0f, height), false) : (most, true);
    }

    /// <param name="taken">What the rest below the messages needs. Suggestions get what is left, less a few lines of messages.</param>
    private float SuggestionsHeight(Conversation convo, int options, float taken)
    {
        if (options == 0 && convo.Draft == null) { convo.SuggestHeight = 0f; return 0f; }
        var room = ImGui.GetContentRegionAvail();
        (convo.SuggestHeight, convo.SuggestScrolls) = SuggestionsRoom(convo, options, room.X,
            MathF.Floor(Math.Max(ImGui.GetFrameHeight() * 1.5f, room.Y - taken - ImGui.GetTextLineHeight() * 4f)));
        return convo.SuggestHeight + ImGui.GetStyle().ItemSpacing.Y;
    }

    private static float StatusHeight(string status) => status.Length == 0 ? 0f
        : ImGui.CalcTextSize(status, false, ImGui.GetContentRegionAvail().X).Y + ImGui.GetStyle().ItemSpacing.Y;

    private void DrawSuggestions(Conversation convo, int options)
    {
        if (convo.SuggestHeight <= 0f) return;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        var visible = ImGui.BeginChild($"##suggest{convo.Key}", new Vector2(0, convo.SuggestHeight), false,
            convo.SuggestScrolls ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        ImGui.PopStyleColor();
        if (visible)
        {
            var width = ImGui.GetContentRegionAvail().X;
            var index = 0;
            foreach (var text in ChipTexts(convo, options).ToArray())
            {
                if (WrappedChip($"##chip{index}", text, width))
                {
                    if (index < options) TakeSuggestion(convo, convo.Check.Options[index]);
                    else if (convo.Draft is { } draft)
                    {
                        SetMessengerText(convo, draft);
                        convo.Draft = null;
                    }
                }

                index++;
            }
        }

        ImGui.EndChild();
    }

    /// <summary>A suggestion button that shows all of its text, on as many lines as it needs.</summary>
    private static bool WrappedChip(string id, string text, float width)
    {
        var lines = WrapText(text, width - ToolPad * 2, width - ToolPad * 2);
        var line = ImGui.GetTextLineHeight();
        // A short one is only as wide as its text.
        var wide = lines.Length > 1 ? width : Math.Min(width, ImGui.CalcTextSize(text).X + ToolPad * 2);
        var size = new Vector2(wide, lines.Length * line + ChipPadY * 2);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var fill = ImGui.IsItemActive() ? Theme.Mix(Theme.Background, Theme.Violet, 0.82f)
            : hovered ? Theme.Mix(Theme.Background, Theme.Violet, 0.58f) : Theme.Mix(Theme.Background, Theme.Blue, 0.30f);
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, Theme.U(fill), 6f, ImDrawFlags.None);
        dl.AddRect(pos, pos + size, Theme.U(Theme.A(Theme.Cyan, hovered ? 0.95f : 0.55f)), 6f, ImDrawFlags.None, 1f);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            dl.AddText(pos + new Vector2(ToolPad, ChipPadY + i * line), Theme.U(Theme.Bright), text.Substring(lines[i].Start, lines[i].Length));
        }

        return clicked;
    }

    private void DrawMessageBox(Conversation convo, bool valid, string status)
    {
        // Grammar suggestions. Clicking one leaves the box, so the suggestion shortcuts pick without leaving.
        if (valid)
        {
            DrawSuggestions(convo, convo.Check.Options.Count);
            if (convo.Check.Options.Count > 0 && config.ReviewChanges) DrawReviewPanel(convo);
        }
        else DrawSuggestions(convo, 0);

        if (status.Length > 0)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
            ImGui.TextWrapped(status);
            ImGui.PopStyleColor();
        }

        DrawWarning(convo);

        // Put a replacement into the box. While it is being typed in, the box's callback does it instead.
        if (convo.PendingText != null && !convo.InputActive)
        {
            convo.Input = convo.PendingText;
            convo.PendingText = null;
            convo.FocusInput = true;
            autocorrect?.Sync(convo.Input, Environment.TickCount64);
        }

        var sendWidth = ImGui.CalcTextSize("Send").X + ImGui.GetStyle().FramePadding.X * 2 + 4f;
        if (convo.FocusInput) { ImGui.SetKeyboardFocusHere(); convo.FocusInput = false; }

        // This ImGui cannot wrap text in a text box, so the box is shown the text with line breaks where it wraps.
        // Each break replaces a space, so the text is the same length and the cursor does not move. Everything else
        // (autocorrect, grammar check, sending) only ever sees the text as one line, in convo.Input.
        convo.WrapWidth = InputWrapWidth();
        if (convo.Input != convo.InputMirror || !convo.InputActive)
        {
            // Changed from outside, or not being typed in: wrap it again for the current width. While you type,
            // the box's callback keeps the wrapping up to date, since ImGui ignores changes made to its text then.
            var wrapped = SoftWrap.Reflow(convo.Input, convo.WrapWidth, ImGui.CalcTextSize(" ").X, MeasureWord);
            if (wrapped != convo.Wrapped) convo.Wrapped = wrapped;
        }

        // Enter sends. A line break typed or pasted in is only a space in a chat message, so the wrapping turns it into one.
        var enter = ImGui.InputTextMultiline($"##input{convo.Key}", ref convo.Wrapped, MessageLimit(convo),
            new Vector2(-(sendWidth + ImGui.GetStyle().ItemSpacing.X), convo.InputHeight),
            ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.CtrlEnterForNewLine | ImGuiInputTextFlags.CallbackAlways,
            (ref ImGuiInputTextCallbackData data) => MessengerInputCallback(convo, ref data));
        convo.InputActive = ImGui.IsItemActive();
        convo.Input = SoftWrap.Flatten(convo.Wrapped);
        convo.InputMirror = convo.Input;

        if (convo.InputActive) messengerInputActive = true;

        ImGui.SameLine();
        var send = Theme.PrimaryButton("Send##send");
        if (enter || send) SendFromMessenger(convo);
        if (convo.InputActive) HandleMessageBoxKeys(convo);
        LiveCheck(convo);

        DrawToolbar(convo);
        DrawReplyPopup(convo);
    }

    /// <summary>
    /// One button of the row under the message box: an icon and a word, as tall as the menus below it. Without room for
    /// the words, only the icon shows. While busy, the icon is a turning circle, so the row never changes width.
    /// </summary>
    private bool ToolButton(string id, FontAwesomeIcon icon, string label, string tooltip, bool wide, bool busy = false, bool main = false, bool themed = false)
    {
        var style = ImGui.GetStyle();
        var glyph = icon.ToIconString();
        ImGui.PushFont(UiBuilder.IconFont);
        var iconSize = ImGui.CalcTextSize(glyph);
        ImGui.PopFont();
        var slot = ToolIconWidth();
        var size = new Vector2(ToolWidth(label, wide), ImGui.GetFrameHeight());
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var held = ImGui.IsItemActive();
        if (hovered) Theme.Tip(tooltip);

        // The game-style window keeps its own colors; the themed one uses a quiet fill that lights up under the mouse.
        uint fill, edge, text, mark;
        if (config.Messenger.XimStyle && !themed)
        {
            fill = ImGui.GetColorU32(held ? ImGuiCol.ButtonActive : hovered ? ImGuiCol.ButtonHovered : ImGuiCol.Button);
            edge = ImGui.GetColorU32(ImGuiCol.Border);
            text = mark = ImGui.GetColorU32(ImGuiCol.Text);
        }
        else
        {
            fill = Theme.U(Theme.A(Theme.Violet, held ? 0.60f : hovered ? 0.42f : main ? 0.26f : 0.14f));
            edge = Theme.U(Theme.A(hovered || main ? Theme.Cyan : Theme.Violet, hovered ? 0.80f : main ? 0.45f : 0.35f));
            text = Theme.U(hovered ? Theme.Bright : Theme.Body);
            mark = Theme.U(Theme.Cyan);
        }

        var dl = ImGui.GetWindowDrawList();
        var rounding = Math.Max(style.FrameRounding, 4f);
        dl.AddRectFilled(pos, pos + size, fill, rounding, ImDrawFlags.None);
        dl.AddRect(pos, pos + size, edge, rounding, ImDrawFlags.None, 1f);

        var left = wide ? pos.X + ToolPad : pos.X + (size.X - slot) / 2f;
        if (busy)
        {
            var center = new Vector2(left + slot / 2f, pos.Y + size.Y / 2f);
            var start = (float)(ImGui.GetTime() * 5.0 % (Math.PI * 2));
            dl.PathArcTo(center, ImGui.GetFontSize() * 0.36f, start, start + 4.4f, 20);
            dl.PathStroke(mark, ImDrawFlags.None, 2f);
        }
        else
        {
            ImGui.PushFont(UiBuilder.IconFont);
            dl.AddText(new Vector2(MathF.Round(left + (slot - iconSize.X) / 2f), MathF.Round(pos.Y + (size.Y - iconSize.Y) / 2f)), mark, glyph);
            ImGui.PopFont();
        }

        if (wide) dl.AddText(new Vector2(left + slot + ToolGap, MathF.Round(pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2f)), text, label);
        return clicked;
    }

    private const float ToolPad = 7f;
    private const float ToolGap = 4f;

    /// <summary>Every icon gets the same room, so the words line up the same way in each button.</summary>
    private static float ToolIconWidth() => MathF.Round(ImGui.GetFontSize() * 1.15f);

    private static float ToolWidth(string label, bool wide) => MathF.Round(
        ToolIconWidth() + ToolPad * 2 + (wide ? ToolGap + ImGui.CalcTextSize(label).X : 0f));

    private void DrawToolbar(Conversation convo)
    {
        const float between = 5f;
        var phrases = QuickPhraseList();
        var review = convo.Check.For == convo.Input && convo.Check.Options.Count > 0 && config.ReviewChanges;
        var main = ToolWidth("Check", true) + ToolWidth("Draft reply", true);
        string[] others = [.. phrases.Length > 0 ? ["Rewrite", "Phrases"] : new[] { "Rewrite" }, .. review ? ["Changes"] : Array.Empty<string>()];
        var gaps = between * (1 + others.Length);
        var space = ImGui.GetContentRegionAvail().X;
        // Not enough room: the lesser buttons drop their words first, then the main ones.
        var words = main + gaps + others.Sum(o => ToolWidth(o, true)) <= space;
        var wide = words || main + gaps + others.Sum(o => ToolWidth(o, false)) <= space;

        if (ToolButton("##check", FontAwesomeIcon.SpellCheck, "Check", $"Check grammar ({KeyLabel(HotkeyAction.Check)})", wide, convo.Check.Busy, main: true))
            StartMessengerCheck(convo);

        ImGui.SameLine(0f, between);
        if (ToolButton("##draftreply", FontAwesomeIcon.Reply, "Draft reply", $"Have the AI draft your answer ({KeyLabel(HotkeyAction.Reply)})", wide, convo.Working, main: true))
            AskOrDraft(convo);

        ImGui.SameLine(0f, between);
        if (ToolButton("##rewrite", FontAwesomeIcon.PencilAlt, "Rewrite", "Rewrite or translate what you typed (needs the AI)", words))
            ImGui.OpenPopup("##rewriteMenu");
        if (ImGui.BeginPopup("##rewriteMenu"))
        {
            foreach (var (label, instruction) in Rewrites)
            {
                if (ImGui.Selectable($"{label}##rw{label}")) StartMessengerRewrite(convo, instruction);
            }

            ImGui.Separator();
            foreach (var language in Languages)
            {
                if (ImGui.Selectable($"Translate to {language}##tr{language}")) StartMessengerRewrite(convo, TranslateInstruction(language));
            }

            ImGui.EndPopup();
        }

        if (phrases.Length > 0)
        {
            ImGui.SameLine(0f, between);
            if (ToolButton("##phrases", FontAwesomeIcon.CommentDots, "Phrases", "Add a quick phrase (edit them in the Messenger tab)", words))
                ImGui.OpenPopup("##phrasesMenu");
            if (ImGui.BeginPopup("##phrasesMenu"))
            {
                for (var i = 0; i < phrases.Length; i++)
                {
                    // Shown the way it will be put in the box.
                    var parts = Phrases.HasParts(phrases[i]);
                    var phrase = parts ? Phrases.Fill(phrases[i], part => PhrasePart(convo, part)) : phrases[i];
                    if (phrase.Length == 0) continue;
                    if (ImGui.Selectable($"{Short(phrase)}##qp{i}")) InsertPhrase(convo, phrase);
                    if (ImGui.IsItemHovered() && (parts || Short(phrase) != phrase)) Theme.Tip(parts ? $"{phrase}\n\nFrom: {phrases[i]}" : phrase);
                }

                ImGui.EndPopup();
            }
        }

        if (review)
        {
            ImGui.SameLine(0f, between);
            if (ToolButton("##reviewChanges", convo.ReviewOpen ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye, "Changes",
                    "Review changes: see exactly what a suggestion changes, and take the changes one by one", words))
            {
                convo.ReviewOpen = !convo.ReviewOpen;
                convo.Review = null;
            }
        }

        // Second row: writing style, and how much of the message is used once it gets long.
        // The two menus share the row; once the message gets long, its size shows at the end.
        var used = Encoding.UTF8.GetByteCount(convo.Input);
        var limit = MessageLimit(convo);
        var count = used * 10 >= limit * 6 ? $"{used}/{limit}" : "";
        var menus = ImGui.GetContentRegionAvail().X - between - (count.Length > 0 ? ImGui.CalcTextSize(count).X + between : 0f);
        ImGui.SetNextItemWidth(MathF.Floor(menus * 0.5f));
        if (ImGui.BeginCombo("##style", config.ActivePreset))
        {
            foreach (var name in config.Presets.Select(p => p.Name).ToList())
            {
                if (!ImGui.Selectable(name, name == config.ActivePreset)) continue;
                Presets.Select(config, name);
                PluginInterface.SavePluginConfig(config);
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered()) Theme.Tip("Writing style (grammar fixes and rewrites)");

        ImGui.SameLine(0f, between);
        ReplyStyleCombo("##replystyle", "Reply: ", MathF.Floor(menus * 0.5f));
        if (ImGui.IsItemHovered()) Theme.Tip("The prompt drafted replies use: a reply style, or one of your Grammar styles");

        if (count.Length > 0)
        {
            ImGui.SameLine(0f, between);
            Colored(used >= limit ? Theme.Magenta : Theme.Dim, count);
            if (ImGui.IsItemHovered()) Theme.Tip("Bytes used of what fits in one chat message");
        }
    }

    private void AskOrDraft(Conversation convo)
    {
        if (config.AskBeforeReply)
        {
            convo.Instruction = "";
            ImGui.OpenPopup(ReplyPopup);
        }
        else DraftMessengerReply(convo, "");
    }

    private void DrawReplyPopup(Conversation convo)
    {
        if (!ImGui.BeginPopup(ReplyPopup)) return;

        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
        ImGui.TextUnformatted("HOW SHOULD I ANSWER?");
        ImGui.PopStyleColor();
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(320);
        var submit = ImGui.InputText("##instruction", ref convo.Instruction, 1000, ImGuiInputTextFlags.EnterReturnsTrue);
        ReplyStyleCombo("##popupstyle", "Reply style: ", 220);

        string? choice = null;
        foreach (var (label, text) in QuickChoices)
        {
            if (Theme.Chip($"{label}##quick")) choice = text;
            ImGui.SameLine();
        }

        ImGui.NewLine();
        if (Theme.PrimaryButton("Draft reply##go") || submit) choice = convo.Instruction.Trim();
        if (choice != null)
        {
            // A quick button keeps anything you typed as extra detail.
            var typed = convo.Instruction.Trim();
            var full = typed.Length > 0 && choice != typed ? $"{choice} {typed}" : choice;
            ImGui.CloseCurrentPopup();
            DraftMessengerReply(convo, full);
        }

        ImGui.EndPopup();
    }

    /// <summary>Keyboard shortcuts for the box you are typing in.</summary>
    private void HandleMessageBoxKeys(Conversation convo)
    {
        var io = ImGui.GetIO();
        if (!io.KeyCtrl && !io.KeyAlt) RecallSent(convo);
        if (checkNow) StartMessengerCheck(convo);
        if (drawKeys.Pressed(HotkeyAction.Reply)) AskOrDraft(convo);

        if (convo.Check.For != convo.Input) return;
        var pick = drawKeys.PickPressed();
        if (pick >= 0 && pick < convo.Check.Options.Count) TakeSuggestion(convo, convo.Check.Options[pick]);
    }

    /// <summary>Up and Down bring back what you sent before, like a command line. Only while the box is empty or showing one.</summary>
    private void RecallSent(Conversation convo)
    {
        if (convo.Sent.Count == 0) return;
        var browsing = convo.Recalled != null && convo.Input == convo.Recalled;
        if (!browsing)
        {
            convo.Recall = -1;
            convo.Recalled = null;
            if (convo.Input.Length != 0) return;
        }

        if (ImGui.IsKeyPressed(ImGuiKey.UpArrow, true))
        {
            ShowSent(convo, convo.Recall < 0 ? convo.Sent.Count - 1 : Math.Max(0, convo.Recall - 1));
        }
        else if (browsing && ImGui.IsKeyPressed(ImGuiKey.DownArrow, true))
        {
            if (convo.Recall >= convo.Sent.Count - 1)
            {
                convo.Recall = -1;
                convo.Recalled = null;
                SetMessengerText(convo, "");
            }
            else
            {
                ShowSent(convo, convo.Recall + 1);
            }
        }
    }

    private void ShowSent(Conversation convo, int index)
    {
        convo.Recall = index;
        convo.Recalled = convo.Sent[index];
        SetMessengerText(convo, convo.Sent[index]);
    }

    /// <summary>Checks after you stop typing, when live checks are on in the Grammar settings.</summary>
    private void LiveCheck(Conversation convo)
    {
        if (!LiveChecksOn || !convo.InputActive) return;
        var now = Environment.TickCount64;
        if (convo.Input != convo.LastSeen)
        {
            convo.LastSeen = convo.Input;
            convo.ChangedAt = now;
        }
        else if (convo.Input.Length > 3 && convo.Input != convo.LastChecked && now - convo.ChangedAt > (config.UseAi ? 1500 : 1200))
        {
            StartMessengerCheck(convo, quiet: true);
        }
    }

    // ---- Messages --------------------------------------------------------------------------------------------

    // The colors XIV Instant Messenger starts with.
    private static readonly Vector4 XimOwnName = new(0.77f, 0.70f, 0.965f, 1f);
    private static readonly Vector4 XimOwnText = new(0.86f, 0.52f, 0.98f, 1f);
    private static readonly Vector4 XimTheirName = new(0.47f, 0.30f, 0.96f, 1f);
    private static readonly Vector4 XimTheirText = new(0.77f, 0.69f, 1f, 1f);

    private string MyDisplayName(MessengerSettings settings) =>
        settings.MyName.Length > 0 ? settings.MyName : PlayerState.CharacterName.Length > 0 ? PlayerState.CharacterName : "You";

    /// <summary>Everything the message list needs to draw a line, worked out once per frame.</summary>
    private readonly record struct Palette(
        bool Xim, bool Compact, Vector4 OwnName, Vector4 OwnText, Vector4 TheirName, Vector4 TheirText, Vector4 Generic,
        string MyName, float SpacingY, float LineHeight);

    private void DrawMessages(Conversation convo)
    {
        var settings = config.Messenger;
        var xim = settings.XimStyle;
        var palette = new Palette(
            xim, settings.Compact,
            Pick(settings.OwnNameColor, xim ? XimOwnName : MyColor),
            Pick(settings.OwnTextColor, xim ? XimOwnText : Theme.Body),
            Pick(settings.TheirNameColor, xim ? XimTheirName : OtherColors[0]),
            Pick(settings.TheirTextColor, xim ? XimTheirText : Theme.Body),
            Pick(settings.TimeColor, xim ? Vector4.One : TimeColor),
            MyDisplayName(settings),
            xim ? settings.LineSpacing : ImGui.GetStyle().ItemSpacing.Y,
            ImGui.GetTextLineHeight());

        // Lines sit tight together, like in XIV Instant Messenger.
        if (xim) ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0f, settings.LineSpacing));

        var count = convo.Messages.Count;
        var first = settings.ShowWholeConversation || ReferenceEquals(convo, viewer) ? 0 : Math.Max(0, count - settings.ShownMessages);
        var width = ImGui.GetContentRegionAvail().X;

        // What a message looks like depends on all of this. If any of it changes, every height is worked out again.
        var layout = HashCode.Combine(MathF.Round(width), ImGui.CalcTextSize(FontProbe).X, settings.FontScale, settings.Compact, settings.ShowTimestamps,
            HashCode.Combine(settings.ShowSeconds, settings.TwentyFourHour, settings.XimStyle, settings.LineSpacing, settings.DaySeparators, palette.MyName));
        if (layout != convo.LayoutKey)
        {
            convo.LayoutKey = layout;
            convo.Heights.Clear();
        }

        while (convo.Heights.Count < count) convo.Heights.Add(-1f);
        if (convo.Heights.Count > count) convo.Heights.RemoveRange(count, convo.Heights.Count - count);

        // Only what is on screen (plus a little) is drawn. Everything else is skipped with an empty gap of the same height.
        var scrollY = ImGui.GetScrollY();
        var viewHeight = ImGui.GetWindowHeight();
        const float margin = 240f;
        var y = ImGui.GetCursorPosY();
        var skipped = 0f;
        var budget = 1500;

        // A search result in the history browser asks to be shown: find where it sits, and scroll there once every height before it is known.
        var target = ReferenceEquals(convo, viewer) ? viewerHighlight : null;
        var jumping = target != null && viewerJump > 0;
        var targetY = -1f;
        var estimated = false;
        // While "Search this conversation" is filtering, a click on a message shows it again in the whole timeline.
        var clickable = ReferenceEquals(convo, viewer) && viewerFind.Length > 0 && ImGui.IsWindowHovered();
        CheckSelection(convo);
        var clickedHere = ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        if (clickedHere) textSel.HitThisFrame = false;
        if (ImGui.IsWindowHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) (textSel.ContextLink, textSel.ContextEntry) = (null, null);
        for (var i = first; i < count; i++)
        {
            var entry = convo.Messages[i];
            if (target != null && ReferenceEquals(entry, target)) targetY = y;

            // The common case: a height we already know, and the message is off screen. Nothing else to do.
            var height = convo.Heights[i];
            if (height >= 0f && (y + height < scrollY - margin || y > scrollY + viewHeight + margin))
            {
                skipped += height;
                y += height;
                continue;
            }

            var date = DateOf(entry.Time);
            var newDay = settings.DaySeparators && (i == first || date != DateOf(convo.Messages[i - 1].Time));
            if (height < 0f)
            {
                // Worked out from the text, without drawing it. Capped per frame so huge logs stay smooth.
                if (budget-- > 0) height = convo.Heights[i] = MeasureMessage(entry, newDay, width, palette, settings);
                else
                {
                    height = palette.LineHeight + palette.SpacingY;
                    if (targetY < 0f) estimated = true;
                }

                if (y + height < scrollY - margin || y > scrollY + viewHeight + margin)
                {
                    skipped += height;
                    y += height;
                    continue;
                }
            }

            if (skipped > 0f)
            {
                ImGui.Dummy(new Vector2(1f, Math.Max(0f, skipped - palette.SpacingY)));
                skipped = 0f;
            }

            var before = ImGui.GetCursorPosY();
            var top = ImGui.GetCursorScreenPos();
            DrawMessage(convo, i, entry, date, newDay, palette, settings);
            var measured = ImGui.GetCursorPosY() - before;
            convo.Heights[i] = measured;
            y += measured;
            if (clickable)
            {
                var min = new Vector2(top.X - 4f, top.Y - 1f);
                var max = new Vector2(top.X + width, top.Y + measured);
                if (ImGui.IsMouseHoveringRect(min, max))
                {
                    ImGui.GetWindowDrawList().AddRectFilled(min, max, Theme.U(Theme.A(Theme.Cyan, 0.10f)));
                    if (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || !textSel.Dragging) Theme.Tip("Click to see this message in the whole conversation");
                }
            }

            if (target != null && ReferenceEquals(entry, target))
            {
                var cyan = Theme.A(Theme.Cyan, 0.16f);
                ImGui.GetWindowDrawList().AddRectFilled(new Vector2(top.X - 4f, top.Y - 1f), new Vector2(top.X + width, top.Y + measured), Theme.U(cyan));
            }
        }

        if (jumping)
        {
            // Keep trying for a moment: heights are worked out in batches, and the real ones replace the estimates as lines are drawn.
            viewerJump--;
            if (targetY >= 0f && !estimated)
            {
                ImGui.SetScrollY(Math.Max(0f, targetY - viewHeight * 0.35f));
                if (viewerJump > 3) viewerJump = 3;
            }
        }

        if (skipped > 0f) ImGui.Dummy(new Vector2(1f, Math.Max(0f, skipped - palette.SpacingY)));
        if (xim) ImGui.PopStyleVar();
        FinishTextInteraction(convo, ReferenceEquals(convo, viewer) && viewerFind.Length > 0, clickedHere);

        static Vector4 Pick(string hex, Vector4 fallback) => hex.Length == 0 ? fallback : Theme.FromHex(hex, fallback);
    }

    private void DrawMessage(Conversation convo, int index, LogEntry entry, string date, bool newDay, Palette p, MessengerSettings settings)
    {
        if (newDay)
        {
            if (p.Xim && DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                Colored(p.Generic, $"[{parsed.ToString("D", CultureInfo.CurrentCulture)}]");
            else DaySeparator(date);
        }

        var nameColor = entry.Mine ? p.OwnName : p.TheirName;
        var textColor = entry.Mine ? p.OwnText : p.TheirText;
        if (!entry.Mine && settings.ColorBySpeaker && convo.Channel != null)
        {
            if (!convo.SpeakerColors.TryGetValue(entry.Speaker, out var slot)) slot = convo.SpeakerColors[entry.Speaker] = convo.SpeakerColors.Count;
            nameColor = OtherColors[slot % OtherColors.Length];
        }

        var name = entry.Mine ? p.MyName : ShortName(entry.Speaker);
        var clock = settings.ShowTimestamps ? Clock(entry.Time, settings) : "";

        if (p.Compact)
        {
            // 12:34:56 [Name] message
            var rowLeft = ImGui.GetCursorScreenPos().X;
            var rowTop = ImGui.GetCursorScreenPos().Y;
            var rowWidth = ImGui.GetContentRegionAvail().X;
            if (clock.Length > 0)
            {
                Colored(p.Generic, clock + " ");
                if (ImGui.IsItemHovered()) Theme.Tip(FullTime(entry.Time, settings));
                ImGui.SameLine(0f, 0f);
            }

            Colored(textColor, "["); ImGui.SameLine(0f, 0f);
            Colored(nameColor, name);
            if (ImGui.IsItemHovered() && !entry.Mine) Theme.Tip(entry.Speaker);
            ImGui.SameLine(0f, 0f);
            Colored(textColor, "] "); ImGui.SameLine(0f, 0f);
            DrawBody(convo, index, entry, textColor, true, rowLeft, rowWidth, ImGui.GetCursorScreenPos().X, rowTop);
            return;
        }

        var top = ImGui.GetCursorScreenPos();
        Colored(nameColor, name);
        if (clock.Length > 0)
        {
            ImGui.SameLine();
            Colored(p.Generic, clock);
            if (ImGui.IsItemHovered()) Theme.Tip(FullTime(entry.Time, settings));
        }

        ImGui.Indent();
        var bodyLeft = ImGui.GetCursorScreenPos().X;
        DrawBody(convo, index, entry, textColor, false, bodyLeft, ImGui.GetContentRegionAvail().X, bodyLeft, top.Y);
        ImGui.Unindent();

        // A colored bar down the left side groups each message with its speaker.
        var bottom = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddRectFilled(new Vector2(top.X - 7f, top.Y + 1f), new Vector2(top.X - 5f, bottom.Y - 2f),
            Theme.U(Theme.A(nameColor, 0.85f)), 1f, ImDrawFlags.None);
        ImGui.Spacing();
    }

    /// <summary>How tall a message will be, worked out from its text. Corrected by the real height once it is drawn.</summary>
    private static float MeasureMessage(LogEntry entry, bool newDay, float width, Palette p, MessengerSettings settings)
    {
        var height = 0f;
        if (newDay) height += (p.Xim ? p.LineHeight : p.LineHeight + 10f) + p.SpacingY;

        if (p.Compact)
        {
            var clock = settings.ShowTimestamps ? Clock(entry.Time, settings) + " " : "";
            var prefix = $"{clock}[{(entry.Mine ? p.MyName : ShortName(entry.Speaker))}] ";
            var room = Math.Max(30f, width - ImGui.CalcTextSize(prefix).X);
            height += Math.Max(p.LineHeight, ImGui.CalcTextSize(entry.Text, false, room).Y) + p.SpacingY;
        }
        else
        {
            var room = Math.Max(30f, width - ImGui.GetStyle().IndentSpacing);
            height += p.LineHeight + p.SpacingY
                      + Math.Max(p.LineHeight, ImGui.CalcTextSize(entry.Text, false, room).Y) + p.SpacingY
                      + ImGui.GetStyle().ItemSpacing.Y;
        }

        return height;
    }

    private static string DateOf(string time) => time.Length >= 10 ? time[..10] : time;

    /// <summary>"Saturday, December 12, 2026 9:05:09 PM", for hovering over a time.</summary>
    private static string FullTime(string time, MessengerSettings settings)
    {
        var space = time.IndexOf(' ');
        return space > 0 && DateTime.TryParse(time[..space], CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? $"{day.ToString("D", CultureInfo.CurrentCulture)}  {Clock(time, settings)}"
            : time;
    }

    private static string ConversationText(Conversation convo) =>
        string.Join('\n', convo.Messages.Select(e => $"[{e.Time}] {(e.Mine ? "Me" : e.Speaker)}: {e.Text}"));

    /// <summary>"Name Surname@World" becomes "Name Surname".</summary>
    private static string ShortName(string name)
    {
        var at = name.IndexOf('@');
        return at > 0 ? name[..at] : name;
    }

    private static readonly Dictionary<string, string> ClockCache = new();
    private static int clockCacheKey;

    /// <summary>The time of a message as shown. Cached, because every visible line asks for it on every frame.</summary>
    private static string Clock(string time, MessengerSettings settings)
    {
        var key = HashCode.Combine(settings.TwentyFourHour, settings.ShowSeconds);
        if (key != clockCacheKey || ClockCache.Count > 4096)
        {
            ClockCache.Clear();
            clockCacheKey = key;
        }

        if (ClockCache.TryGetValue(time, out var cached)) return cached;
        return ClockCache[time] = FormatClock(time, settings);
    }

    private static string FormatClock(string time, MessengerSettings settings)
    {
        var space = time.IndexOf(' ');
        var clock = space >= 0 ? time[(space + 1)..] : time;
        // Older log lines only have hours and minutes.
        if (!DateTime.TryParseExact(clock, ["HH:mm:ss", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return clock;
        // No invented seconds for old lines.
        var seconds = settings.ShowSeconds && clock.Length > 5;
        var format = settings.TwentyFourHour
            ? seconds ? "HH:mm:ss" : "HH:mm"
            : seconds ? "h:mm:ss tt" : "h:mm tt";
        return parsed.ToString(format, CultureInfo.InvariantCulture);
    }

    // ---- Settings tab ----------------------------------------------------------------------------------------

    private bool DrawMessengerTab()
    {
        var settings = config.Messenger;
        var changed = false;

        var enabled = settings.Enabled;
        if (ImGui.Checkbox("Use the messenger", ref enabled)) { settings.Enabled = enabled; changed = true; }
        Theme.Hint("A window for each person you talk to, like an instant messenger. Tells open one by themselves. " +
                   "Messages are only sent when you press Enter or Send in a window. Grammar checks, AI replies and autocorrect all work in its message box.");
        Heading("History");
        if (Theme.PrimaryButton("Browse chat history")) OpenHistory();
        Theme.Hint("Everyone you have talked to, sorted by when you last or first talked. Read a whole conversation, filter it by day or text, copy it, or save it as a text file. Also /gim history.");
        if (!settings.Enabled) return changed;

        Heading("Open a conversation");
        ImGui.InputText("Player", ref newPlayer, 60);
        ImGui.SameLine();
        if (Theme.PrimaryButton("Open##player"))
        {
            if (ParseConversationKey(newPlayer) is { } key) { OpenConversation(key); newPlayer = ""; }
            else status = "Type a name like Name Surname@World.";
        }

        Theme.Hint("Name Surname@World. In game you can also right-click a player and choose Open in messenger, or type /gim Name Surname@World.");

        var channels = ChatChannel.All;
        newChannel = Math.Clamp(newChannel, 0, channels.Count - 1);
        if (ImGui.BeginCombo("Channel", channels[newChannel].Label))
        {
            for (var i = 0; i < channels.Count; i++)
            {
                if (ImGui.Selectable(channels[i].Label, i == newChannel)) newChannel = i;
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (Theme.PrimaryButton("Open##channel")) OpenConversation(channels[newChannel].Key);

        var recent = history.RecentPlayers().Where(p => !conversations.TryGetValue(p, out var c) || !c.Open).Take(8).ToArray();
        if (recent.Length > 0)
        {
            Heading("Recent");
            var used = 0f;
            foreach (var player in recent)
            {
                // As many on a row as fit.
                var chip = ImGui.CalcTextSize(player).X + ImGui.GetStyle().FramePadding.X * 2;
                if (used > 0f && used + chip <= ImGui.GetContentRegionAvail().X) ImGui.SameLine();
                else used = 0f;
                if (Theme.Chip($"{player}##recent")) OpenConversation(player);
                used += chip + ImGui.GetStyle().ItemSpacing.X;
            }
        }

        if (conversationOrder.Count > 0)
        {
            Heading("This session");
            foreach (var convo in conversationOrder.ToArray())
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(convo.Title + (convo.Unread > 0 ? $"  ({convo.Unread} unread)" : ""));
                ImGui.SameLine();
                if (Theme.Quiet((convo.Open ? "Close" : "Open") + $"##toggle{convo.Key}"))
                {
                    if (convo.Open) CloseConversation(convo);
                    else OpenConversation(convo.Key);
                }
            }
        }

        Heading("Behavior");
        var tabbed = settings.Tabbed;
        if (ImGui.Checkbox("Put conversations in tabs, in one window", ref tabbed)) { settings.Tabbed = tabbed; changed = true; }
        var incoming = settings.OpenOnIncomingTell;
        if (ImGui.Checkbox("Open a window when someone tells me", ref incoming)) { settings.OpenOnIncomingTell = incoming; changed = true; }
        var outgoing = settings.OpenOnOutgoingTell;
        if (ImGui.Checkbox("Open a window when I tell someone from the chat bar", ref outgoing)) { settings.OpenOnOutgoingTell = outgoing; changed = true; }
        var hide = settings.HideNativeTells;
        if (ImGui.Checkbox("Hide tells in the game chat while their window is open", ref hide)) { settings.HideNativeTells = hide; changed = true; }
        var keepLogs = settings.KeepLogs;
        if (ImGui.Checkbox("Keep my conversation history and show it again next time", ref keepLogs)) { settings.KeepLogs = keepLogs; changed = true; }
        Theme.Hint("Messages are saved as logs, one per person or channel, and loaded into the window when it opens. They are the same logs as in the Chat logs tab.");
        var remember = settings.RememberOpen;
        if (ImGui.Checkbox("Reopen my conversations when the game starts", ref remember)) { settings.RememberOpen = remember; changed = true; }
        var flash = settings.FlashOnUnread;
        if (ImGui.Checkbox("Flash the title bar for unread messages", ref flash)) { settings.FlashOnUnread = flash; changed = true; }
        var sound = settings.Sound;
        if (ImGui.SliderInt("New message sound", ref sound, 0, 16, sound == 0 ? "Off" : "Sound %d")) { settings.Sound = Math.Clamp(sound, 0, 16); changed = true; }
        if (settings.Sound > 0)
        {
            ImGui.SameLine();
            if (Theme.Quiet("Test")) Framework.RunOnFrameworkThread(() => FFXIVClientStructs.FFXIV.Client.UI.UIGlobals.PlayChatSoundEffect((uint)settings.Sound));
        }

        Heading("Quick phrases");
        ImGui.TextUnformatted("One per line. Pick one from Phrases in a message window to add it.");
        var phrasesText = settings.QuickPhrases;
        if (ImGui.InputTextMultiline("##quickphrases", ref phrasesText, 3000, new Vector2(-1, 90))) { settings.QuickPhrases = phrasesText; changed = true; }
        Theme.Hint("These are filled in when you pick a phrase, as in \"Hi {name}, I'm in {place}\":\n" + string.Join("\n", Phrases.Parts.Select(p => $"{{{p.Name}}} = {p.Means}")));
        Theme.Hint("In a message box: Up and Down bring back what you sent before. Rewrite changes the tone or translates what you typed, and shows the results like a grammar check.");

        Heading("Look");
        var xim = settings.XimStyle;
        if (ImGui.BeginCombo("Style", xim ? "XIV Instant Messenger" : "Grammar Chat theme"))
        {
            if (ImGui.Selectable("XIV Instant Messenger", xim)) { settings.XimStyle = true; changed = true; }
            if (ImGui.Selectable("Grammar Chat theme", !xim)) { settings.XimStyle = false; changed = true; }
            ImGui.EndCombo();
        }

        Theme.Hint("XIV Instant Messenger: a plain game-style window, lines like 12:34:56 [Name] message, and its violet colors.");

        var compact = settings.Compact;
        if (ImGui.Checkbox("One line per message", ref compact)) { settings.Compact = compact; changed = true; }
        var stamps = settings.ShowTimestamps;
        if (ImGui.Checkbox("Show times", ref stamps)) { settings.ShowTimestamps = stamps; changed = true; }
        if (settings.ShowTimestamps)
        {
            // Both formats are shown with an example, using the current seconds setting.
            const string sample = "2026-12-12 21:05:09";
            var seconds = settings.ShowSeconds;
            var clock24 = $"24-hour  ({Clock(sample, new MessengerSettings { TwentyFourHour = true, ShowSeconds = seconds })})";
            var clock12 = $"12-hour  ({Clock(sample, new MessengerSettings { TwentyFourHour = false, ShowSeconds = seconds })})";
            if (ImGui.BeginCombo("Clock", settings.TwentyFourHour ? clock24 : clock12))
            {
                if (ImGui.Selectable(clock24, settings.TwentyFourHour)) { settings.TwentyFourHour = true; changed = true; }
                if (ImGui.Selectable(clock12, !settings.TwentyFourHour)) { settings.TwentyFourHour = false; changed = true; }
                ImGui.EndCombo();
            }

            if (ImGui.Checkbox("Show seconds", ref seconds)) { settings.ShowSeconds = seconds; changed = true; }
            Theme.Hint("Used in messenger windows and in the Logs tab. Hover a time to see the full date.");
        }

        var days = settings.DaySeparators;
        if (ImGui.Checkbox("Show the date when the day changes", ref days)) { settings.DaySeparators = days; changed = true; }
        var bySpeaker = settings.ColorBySpeaker;
        if (ImGui.Checkbox("A color for each speaker in channels", ref bySpeaker)) { settings.ColorBySpeaker = bySpeaker; changed = true; }
        var scale = settings.FontScale;
        if (ImGui.SliderFloat("Text size", ref scale, 0.7f, 1.8f, "%.2f")) { settings.FontScale = scale; changed = true; }
        var spacing = settings.LineSpacing;
        if (ImGui.SliderFloat("Space between lines", ref spacing, 0f, 12f, "%.0f")) { settings.LineSpacing = spacing; changed = true; }
        var whole = settings.ShowWholeConversation;
        if (ImGui.Checkbox("Show the whole conversation", ref whole))
        {
            settings.ShowWholeConversation = whole;
            ReloadConversations();
            changed = true;
        }

        Theme.Hint("Scroll up to see everything you ever said to this person. Logs never delete anything, and only the messages on screen are drawn, so a very long conversation stays smooth.");
        if (!settings.ShowWholeConversation)
        {
            var shown = settings.ShownMessages;
            if (ImGui.SliderInt("Messages shown", ref shown, 20, 1000)) { settings.ShownMessages = Math.Clamp(shown, 20, 1000); changed = true; }
            // Open windows only hold what was asked for before, so read the rest.
            if (ImGui.IsItemDeactivatedAfterEdit()) ReloadConversations();
        }
        var myName = settings.MyName;
        if (ImGui.InputText("My name in windows", ref myName, 30)) { settings.MyName = myName; changed = true; }
        Theme.Hint("Leave it empty to show your character's name.");

        Heading("Transparency");
        var fade = settings.Fade;
        if (ImGui.Checkbox("Fade windows when I am not using them", ref fade)) { settings.Fade = fade; changed = true; }
        if (settings.Fade)
        {
            var idle = settings.FadeMin;
            if (ImGui.SliderFloat("Opacity when idle", ref idle, 0.1f, 1f, "%.2f")) { settings.FadeMin = idle; settings.FadeMax = Math.Max(settings.FadeMax, idle); changed = true; }
            var active = settings.FadeMax;
            if (ImGui.SliderFloat("Opacity when active", ref active, 0.1f, 1f, "%.2f")) { settings.FadeMax = active; settings.FadeMin = Math.Min(settings.FadeMin, active); changed = true; }
            var speed = settings.FadeSpeed;
            if (ImGui.SliderFloat("Fade speed", ref speed, 0.005f, 0.2f, "%.3f")) { settings.FadeSpeed = speed; changed = true; }
            var hover = settings.BrightenOnHover;
            if (ImGui.Checkbox("Brighten when the mouse is over a window", ref hover)) { settings.BrightenOnHover = hover; changed = true; }
            Theme.Hint("A window is fully visible while it is focused, has unread messages, or is hovered. Otherwise it fades to the idle opacity. Right-click a window to switch fading on or off.");
        }

        var opacity = settings.Opacity;
        if (ImGui.SliderFloat("Background opacity", ref opacity, 0.1f, 1f, "%.2f")) { settings.Opacity = opacity; changed = true; }

        Heading("Colors");
        var defaultXim = settings.XimStyle;
        changed |= PickColor("My name", settings.OwnNameColor, defaultXim ? XimOwnName : MyColor, hex => settings.OwnNameColor = hex);
        changed |= PickColor("My messages", settings.OwnTextColor, defaultXim ? XimOwnText : Theme.Body, hex => settings.OwnTextColor = hex);
        changed |= PickColor("Their name", settings.TheirNameColor, defaultXim ? XimTheirName : OtherColors[0], hex => settings.TheirNameColor = hex);
        changed |= PickColor("Their messages", settings.TheirTextColor, defaultXim ? XimTheirText : Theme.Body, hex => settings.TheirTextColor = hex);
        changed |= PickColor("Times and dates", settings.TimeColor, defaultXim ? Vector4.One : TimeColor, hex => settings.TimeColor = hex);
        Theme.Hint("Colors you have not changed follow the style above.");

        return changed;
    }

    private static bool PickColor(string label, string hex, Vector4 themeColor, Action<string> set)
    {
        var color = hex.Length == 0 ? themeColor : Theme.FromHex(hex, themeColor);
        var rgb = new Vector3(color.X, color.Y, color.Z);
        var changed = false;
        if (ImGui.ColorEdit3(label, ref rgb, ImGuiColorEditFlags.NoInputs)) { set(Theme.ToHex(rgb)); changed = true; }
        if (hex.Length > 0)
        {
            ImGui.SameLine();
            if (Theme.Quiet($"Use theme##{label}")) { set(""); changed = true; }
        }

        return changed;
    }
}
