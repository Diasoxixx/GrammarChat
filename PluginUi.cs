using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace GrammarChat;

/// <summary>The main window: one tab per task.</summary>
public sealed partial class Plugin
{
    private bool showGrammarTab;

    private void DrawWindow()
    {
        if (!open) return;
        StepToday();
        ImGui.SetNextWindowSize(new Vector2(760, 700), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSizeConstraints(new Vector2(620, 420), new Vector2(float.MaxValue, float.MaxValue));
        using var theme = Theme.Push(); // Popped after End, so other plugins keep their own look.
        if (ImGui.Begin("Grammar Chat v0.63.0###GrammarChatUi", ref open))
        {
            DrawBanner();
            if (config.UseAi && !Ai.Ready(config))
                Theme.Notice(Theme.Magenta, $"Set up {Providers.Get(config.Provider).Name} in the Connection tab to start.");

            if (showGrammarTab) settingsPage = "Grammar";
            if (showMessengerTab) settingsPage = "Messenger";
            if (showGrammarTab || showMessengerTab) settingFind = "";
            showGrammarTab = showMessengerTab = false;

            ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
            if (ImGui.BeginChild("##menu", new Vector2(MenuWidth(), 0), false)) DrawMenu();
            ImGui.EndChild();
            ImGui.SameLine();
            // Each page is its own child, so it remembers how far you scrolled.
            var visible = ImGui.BeginChild(settingFind.Trim().Length > 0 ? "##found" : $"##page{settingsPage}", Vector2.Zero, false);
            ImGui.PopStyleColor();
            if (visible)
            {
                ImGui.Dummy(new Vector2(0f, 1f));
                ImGui.PushItemWidth(-Math.Min(200f, ImGui.GetContentRegionAvail().X * 0.42f)); // Leaves room for the labels on the right.
                var changed = false;
                if (settingFind.Trim().Length > 0) DrawFoundSettings();
                else changed = Pages().First(p => p.Name == settingsPage).Draw();
                ImGui.PopItemWidth();
                if (changed) PluginInterface.SavePluginConfig(config);
            }

            ImGui.EndChild();
            Theme.InnerGlow(false);
        }

        ImGui.End();
    }

    private void DrawBanner()
    {
        var hasKey = Ai.Ready(config);
        string pill;
        Vector4 color;
        if (busy) { pill = "WORKING"; color = Theme.Magenta; }
        else if (config.UseAi) { pill = hasKey ? "AI READY" : "NO API KEY"; color = hasKey ? Theme.Cyan : Theme.Magenta; }
        else { pill = "LANGUAGETOOL"; color = Theme.Violet; }

        var subtitle = config.UseAi ? "AI grammar and replies for your chat bar" : "LanguageTool grammar for your chat bar";
        Theme.Banner(subtitle, pill, color, busy);
    }

    // ---- The menu on the left ----

    private string settingsPage = "Grammar";
    private (string Name, FontAwesomeIcon Icon, Func<bool> Draw)[]? pages;

    /// <summary>The pages of the window. Drawing one returns true if a setting changed.</summary>
    private (string Name, FontAwesomeIcon Icon, Func<bool> Draw)[] Pages() => pages ??=
    [
        (TodayPage, FontAwesomeIcon.CalendarDay, DrawTodayPage),
        ("Grammar", FontAwesomeIcon.SpellCheck, DrawGrammarTab),
        (MistakesPage, FontAwesomeIcon.GraduationCap, DrawMistakesPage),
        ("Replies", FontAwesomeIcon.Reply, DrawRepliesTab),
        ("Smart", FontAwesomeIcon.Magic, DrawSmartTab),
        ("Messenger", FontAwesomeIcon.CommentDots, DrawMessengerTab),
        ("Chat logs", FontAwesomeIcon.Book, DrawLogsTab),
        ("Usage", FontAwesomeIcon.ChartBar, DrawUsageTab),
        ("Keys", FontAwesomeIcon.Keyboard, DrawKeysTab),
        ("Connection", FontAwesomeIcon.Plug, DrawConnectionTab),
        ("Look", FontAwesomeIcon.Palette, DrawLookTab),
        (BackupPage, FontAwesomeIcon.Save, DrawBackupPage),
        (SelfTestPage, FontAwesomeIcon.Heartbeat, DrawSelfTestPage),
        (WhatsNewPage, FontAwesomeIcon.Star, DrawWhatsNewPage),
    ];

    private float MenuWidth() => Pages().Max(p => ImGui.CalcTextSize(p.Name).X) + ToolIconWidth() + 38f;

    private void DrawMenu()
    {
        var dl = ImGui.GetWindowDrawList();
        var slot = ToolIconWidth();
        var size = new Vector2(ImGui.GetContentRegionAvail().X - 4f, ImGui.GetTextLineHeight() + 14f);
        ImGui.SetNextItemWidth(size.X);
        // Enter goes to the best match.
        if (ImGui.InputTextWithHint("##settingFind", "Find a setting", ref settingFind, 60, ImGuiInputTextFlags.EnterReturnsTrue)
            && FindSetting.Search(settingFind).FirstOrDefault() is { } best) GoToSetting(best);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0f, 3f));
        foreach (var (name, icon, _) in Pages())
        {
            var pos = ImGui.GetCursorScreenPos();
            if (ImGui.InvisibleButton($"##menu{name}", size))
            {
                GoToPage(name);
            }

            var chosen = settingsPage == name && settingFind.Trim().Length == 0;
            var hovered = ImGui.IsItemHovered();
            if (chosen || hovered) dl.AddRectFilled(pos, pos + size, Theme.U(Theme.A(Theme.Violet, chosen ? 0.38f : 0.18f)), 6f, ImDrawFlags.None);
            if (chosen) dl.AddRectFilled(pos + new Vector2(0f, 6f), pos + new Vector2(3f, size.Y - 6f), Theme.U(Theme.Cyan), 2f, ImDrawFlags.None);

            var glyph = icon.ToIconString();
            ImGui.PushFont(UiBuilder.IconFont);
            var glyphSize = ImGui.CalcTextSize(glyph);
            dl.AddText(new Vector2(MathF.Round(pos.X + 10f + (slot - glyphSize.X) / 2f), MathF.Round(pos.Y + (size.Y - glyphSize.Y) / 2f)),
                Theme.U(chosen ? Theme.Cyan : Theme.Dim), glyph);
            ImGui.PopFont();
            dl.AddText(new Vector2(pos.X + 18f + slot, pos.Y + 7f), Theme.U(chosen || hovered ? Theme.Bright : Theme.Body), name);
            if (name == TodayPage && today.ForYou.Count > 0)
            {
                var count = today.ForYou.Count.ToString();
                dl.AddText(new Vector2(pos.X + size.X - ImGui.CalcTextSize(count).X - 8f, pos.Y + 7f), Theme.U(Theme.Magenta), count);
            }

            if (name == WhatsNewPage && WhatsNew.AnyNew(config.NewsSeen))
                dl.AddCircleFilled(new Vector2(pos.X + size.X - 12f, pos.Y + size.Y / 2f), 4f, Theme.U(Theme.Magenta));
        }

        ImGui.PopStyleVar();
    }

    private void GoToPage(string name)
    {
        settingsPage = name;
        settingFind = "";
        backupArmed = "";
        confirmDelete = friendForgetArmed = mistakesClearArmed = false; // "Click again to delete" doesn't wait for you on another page.
    }

    // ---- Finding a setting ----

    private string settingFind = "";
    /// <summary>The section to scroll to and light up, until when.</summary>
    private static string seekSection = "";
    private static bool seekScroll;
    private static long seekUntil;

    private void GoToSetting(SettingEntry entry)
    {
        GoToPage(entry.Page);
        seekSection = entry.Section;
        seekScroll = true;
        seekUntil = Environment.TickCount64 + 2500;
    }

    private void DrawFoundSettings()
    {
        var found = FindSetting.Search(settingFind);
        Heading("Settings");
        if (found.Count == 0) Theme.Hint("Nothing found. Try one word, like \"sound\" or \"color\".");
        for (var i = 0; i < found.Count; i++)
        {
            var entry = found[i];
            if (ImGui.Selectable($"{entry.Label}##found{i}")) GoToSetting(entry);
            Colored(Theme.Dim, entry.Section.Length > 0 ? $"{entry.Page}, {entry.Section}" : entry.Page);
            ImGui.Dummy(new Vector2(0f, 4f));
        }
    }

    private static bool Seeking(string section) => section == seekSection && section.Length > 0 && Environment.TickCount64 < seekUntil;

    /// <summary>Call right after drawing the section's title: scrolls to it once, and lights it up for a moment.</summary>
    private static void ShowIfSought(string section)
    {
        if (!Seeking(section)) return;
        if (seekScroll) { ImGui.SetScrollHereY(0.1f); seekScroll = false; }
        var glow = Math.Clamp((seekUntil - Environment.TickCount64) / 2500f, 0f, 1f);
        var top = ImGui.GetItemRectMin();
        ImGui.GetWindowDrawList().AddRectFilled(top, new Vector2(top.X + ImGui.GetContentRegionAvail().X, ImGui.GetItemRectMax().Y), Theme.U(Theme.A(Theme.Cyan, 0.35f * glow)), 4f, ImDrawFlags.None);
    }

    private static void Heading(string text)
    {
        ImGui.BeginGroup();
        Theme.Section(text);
        ImGui.EndGroup();
        ShowIfSought(text);
    }

    /// <summary>A part of a page that opens when you click it, or when the search leads there.</summary>
    private static bool Foldout(string label)
    {
        if (Seeking(label) && seekScroll) ImGui.SetNextItemOpen(true);
        var opened = ImGui.CollapsingHeader(label);
        ShowIfSought(label);
        return opened;
    }

    /// <summary>
    /// A drop-down for the prompt replies use: your reply styles, then your grammar styles. Picking one saves it.
    /// Returns true when another one was picked.
    /// </summary>
    private bool ReplyStyleCombo(string id, string previewPrefix, float width)
    {
        var picked = false;
        if (width > 0) ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo(id, previewPrefix + ReplyStyles.Label(config)))
        {
            var usingGrammar = ReplyStyles.ActiveGrammar(config)?.Name;
            foreach (var name in config.ReplyPresets.Select(p => p.Name).ToList())
            {
                if (!ImGui.Selectable($"{name}##reply", usingGrammar == null && name == config.ActiveReplyPreset)) continue;
                ReplyStyles.Select(config, name);
                PluginInterface.SavePluginConfig(config);
                picked = true;
            }

            if (config.Presets.Count > 0)
            {
                ImGui.Separator();
                Colored(Theme.Dim, "FROM YOUR GRAMMAR STYLES");
                foreach (var name in config.Presets.Select(p => p.Name).ToList())
                {
                    if (!ImGui.Selectable($"{ReplyStyles.GrammarPrefix}{name}##grammar", usingGrammar == name)) continue;
                    ReplyStyles.UseGrammar(config, name);
                    PluginInterface.SavePluginConfig(config);
                    picked = true;
                }
            }

            ImGui.EndCombo();
        }

        return picked;
    }

    private bool DrawGrammarTab()
    {
        var changed = false;
        Theme.Notice(Theme.Cyan, $"Type in the chat bar, then press {KeyLabel(HotkeyAction.Check)}.");

        // Results for /grammar <text>.
        if (!fromChatBar)
        {
            if (status.Length > 0) Theme.Notice(Theme.Blue, status);
            if (result is { } r)
            {
                for (var i = 0; i < r.Options.Count; i++)
                {
                    Theme.Notice(Theme.Violet, r.Options[i]);
                    if (Theme.PrimaryButton($"Copy##{i}")) CopyText(prefix + r.Options[i]);
                }
            }
        }

        Heading("Writing style");
        if (ImGui.BeginCombo("Style", config.ActivePreset))
        {
            foreach (var name in config.Presets.Select(p => p.Name).ToList())
            {
                if (ImGui.Selectable(name, name == config.ActivePreset)) { Presets.Select(config, name); changed = true; }
            }

            ImGui.EndCombo();
        }

        if (Foldout("Edit or add a style"))
        {
            var prompt = config.SystemPrompt;
            ImGui.TextUnformatted("System prompt");
            if (ImGui.InputTextMultiline("##prompt", ref prompt, MaxPromptBytes, new Vector2(-1, 140))) { Presets.Edit(config, prompt); changed = true; }
            if (ImGui.Button("Reset prompt"))
            {
                Presets.Edit(config, Presets.BuiltIn.GetValueOrDefault(config.ActivePreset, Configuration.DefaultPrompt));
                changed = true;
            }

            if (!Presets.BuiltIn.ContainsKey(config.ActivePreset))
            {
                ImGui.SameLine();
                if (Theme.DangerButton("Delete this style")) { Presets.Delete(config); changed = true; }
            }

            ImGui.InputText("New style name", ref newPreset, 40);
            if (Theme.PrimaryButton("Save as new style") && Presets.SaveAs(config, newPreset)) { newPreset = ""; changed = true; }
        }

        changed |= DrawGameWords();

        Heading("Review changes");
        var review = config.ReviewChanges;
        if (ImGui.Checkbox("Show the \"Review changes\" button with suggestions", ref review)) { config.ReviewChanges = review; changed = true; }
        Theme.Hint("Compares your text with a suggestion word by word, so you can take changes one by one. Point at a change to see why, when there is a simple rule for it. " +
                   "Turning it off only hides the button: clicking a suggestion or using its shortcut still takes it whole.");

        Heading("Other text boxes");
        var external = config.ExternalInput;
        if (ImGui.Checkbox("Text boxes in other plugins (AetherLove, Aetherphone, any plugin)", ref external)) { config.ExternalInput = external; changed = true; }
        ImGui.BeginDisabled(!config.ExternalInput);
        var filter = config.ExternalFilter;
        if (ImGui.InputTextWithHint("Only windows named", "Empty: every plugin window", ref filter, 200)) { config.ExternalFilter = filter; changed = true; }
        var ignore = config.ExternalIgnore;
        if (ImGui.InputTextWithHint("Skip windows named", "e.g. Dalamud, Settings", ref ignore, 200)) { config.ExternalIgnore = ignore; changed = true; }
        var breakModes = new[] { "Auto: drop wrapping breaks", "Keep every line break", "Turn line breaks into spaces" };
        var breaks = Math.Clamp(config.ExternalLineBreaks, 0, breakModes.Length - 1);
        if (ImGui.Combo("Line breaks", ref breaks, breakModes, breakModes.Length)) { config.ExternalLineBreaks = breaks; changed = true; }
        ImGui.EndDisabled();
        var native = config.NativeInput;
        if (ImGui.Checkbox("The game's own text boxes (party finder, mail, search info...)", ref native)) { config.NativeInput = native; changed = true; }
        Theme.Hint($"Type in the box and press {KeyLabel(HotkeyAction.Check)}, then click a suggestion (or use its shortcut) to put it in. In a plugin's box, this reads the box with a real Ctrl+A and Ctrl+C " +
                   "(your clipboard is put back after), and a suggestion is typed in without using the clipboard. Names are comma separated and only need part of the window's name. " +
                   "Password boxes can't be read, and nothing is sent for you.");
        Theme.Hint(detectedBox.Length > 0 ? $"Last box you typed in: {detectedBox}." : "Click into a text box in another window to see it named here.");

        Heading("Autocorrect");
        var firstLetter = config.CapitalizeFirstLetter;
        if (ImGui.Checkbox("Capitalize the first letter I type", ref firstLetter)) { config.CapitalizeFirstLetter = firstLetter; changed = true; }
        if (config.CapitalizeFirstLetter && !config.AutocorrectTyping)
        {
            Theme.Hint(autocorrectState);
            Theme.Hint("A letter typed after /p, /tell and the like counts too. Works in the chat bar, messenger windows and other plugins' boxes " +
                       "(with \"Text boxes in other plugins\" on). Backspace right after keeps the small letter.");
        }

        var typing = config.AutocorrectTyping;
        if (ImGui.Checkbox("Fix words as I type (experimental)", ref typing)) { config.AutocorrectTyping = typing; changed = true; }
        Theme.Hint("English only. Free and offline. Press Backspace right after a fix to undo it, and the word is remembered.");
        if (config.AutocorrectTyping)
        {
            var capitals = config.AutocorrectCapitals;
            if (ImGui.Checkbox("Capitalize the first word of a sentence", ref capitals)) { config.AutocorrectCapitals = capitals; changed = true; }

            ImGui.TextUnformatted("Shortcuts: one per line, like  brb=be right back");
            var shortcutLines = config.Shortcuts;
            if (ImGui.InputTextMultiline("##shortcuts", ref shortcutLines, 2000, new Vector2(-1, 70))) { config.Shortcuts = shortcutLines; changed = true; }

            var last = autocorrect?.Last;
            Theme.Hint(autocorrectState);
            Theme.Hint(last == null
                ? "No fix yet."
                : $"Last: {last.Kind} \"{last.From}\" -> \"{last.To}\". Fixes this session: {autocorrect!.Fixes}.");
        }

        Heading("Suggestions");
        var count = config.Suggestions;
        if (ImGui.SliderInt("How many (AI only)", ref count, 1, 5)) { config.Suggestions = Math.Clamp(count, 1, 5); changed = true; }
        var apply = config.ApplyToChatBar;
        if (ImGui.Checkbox("Put my choice in the chat bar (off: copy it)", ref apply)) { config.ApplyToChatBar = apply; changed = true; }

        if (config.UseAi)
        {
            var live = config.AutoCheckAi;
            if (ImGui.Checkbox("Check while I type (uses credit)", ref live)) { config.AutoCheckAi = live; changed = true; }
        }
        else
        {
            var live = config.AutoCheck;
            ImGui.BeginDisabled(config.IsPublicServer);
            if (ImGui.Checkbox("Check while I type (own server only)", ref live)) { config.AutoCheck = live; changed = true; }
            ImGui.EndDisabled();
        }

        Heading("Model");
        changed |= ModelInput(config);
        if (Foldout("Advanced")) changed |= DrawAdvanced(config, new AiOptions());
        return changed;
    }

    private bool DrawRepliesTab()
    {
        var changed = false;
        var drafts = config.DraftReplies;
        if (ImGui.Checkbox("Draft a reply when a tell arrives", ref drafts)) { config.DraftReplies = drafts; changed = true; }
        var askFirst = config.AskBeforeReply;
        if (ImGui.Checkbox("Ask me how to answer first", ref askFirst)) { config.AskBeforeReply = askFirst; changed = true; }
        var partyDrafts = config.DraftPartyReplies;
        if (ImGui.Checkbox("Draft a reply when a party message arrives", ref partyDrafts)) { config.DraftPartyReplies = partyDrafts; changed = true; }
        Theme.Hint($"{KeyLabel(HotkeyAction.Reply)} drafts a reply to your latest tell or party message, or right-click a player and pick Reply to this person. Nothing is sent for you.");

        Heading("Replies in other plugins");
        Theme.Hint($"Copy a message in any plugin, click in the box you type in, and press {KeyLabel(HotkeyAction.Reply)}. The draft goes in that box when you click it. " +
                   "Needs \"Text boxes in other plugins\" on, in the Grammar tab.");
        changed |= DrawChatBoxSettings();
        var aetherLove = config.ReadAetherLove;
        if (ImGui.Checkbox("Read my open AetherLove chat, so I don't have to copy", ref aetherLove)) { config.ReadAetherLove = aetherLove; changed = true; }
        Theme.Hint("Works in AetherLove's match chat and its Messenger app. When you ask for a draft, the newest messages of the open chat, also what the other person wrote, " +
                   $"go to {Providers.Get(config.Provider).Name}. AetherLove encrypts those chats, so think about whether they would mind. Nothing is saved. An AetherLove update can break this; copying still works then.");

        Heading("How replies sound");
        if (ReplyStyleCombo("Reply prompt", "", 0)) changed = true;
        Theme.Hint("Choose the prompt replies use: one of your reply styles, or one of your Grammar styles. You can also switch in a messenger window, or with /grammar replystyle <name>.");

        if (ReplyStyles.ActiveGrammar(config) is { } grammar)
        {
            // A grammar style is shared with the Grammar tab, so it is changed there, not here.
            Theme.Notice(Theme.Violet,
                $"Replies use your Grammar style \"{grammar.Name}\". It is read each time a reply is drafted, so editing it in the Grammar tab changes the replies too. " +
                "It is wrapped so the model writes an answer in that style, instead of correcting the message it was given.");
            if (ImGui.CollapsingHeader("See the prompt replies will use"))
            {
                var used = ReplyStyles.Prompt(config);
                ImGui.InputTextMultiline("##replyused", ref used, MaxPromptBytes, new Vector2(-1, 170), ImGuiInputTextFlags.ReadOnly);
                ImGui.InputText("Name for a copy##replycopy", ref newReplyPreset, 40);
                if (Theme.PrimaryButton("Copy into an editable reply style##replycopybtn") && ReplyStyles.CopyGrammar(config, newReplyPreset))
                {
                    newReplyPreset = "";
                    changed = true;
                }
            }
        }
        else if (Foldout("Edit or add a reply style"))
        {
            var replyPrompt = config.ReplyPrompt;
            ImGui.TextUnformatted("Reply prompt");
            if (ImGui.InputTextMultiline("##replyprompt", ref replyPrompt, MaxPromptBytes, new Vector2(-1, 140))) { ReplyStyles.Edit(config, replyPrompt); changed = true; }
            if (ImGui.Button("Reset prompt##reply"))
            {
                ReplyStyles.Edit(config, ReplyStyles.BuiltIn.GetValueOrDefault(config.ActiveReplyPreset, Configuration.DefaultReplyPrompt));
                changed = true;
            }

            if (!ReplyStyles.BuiltIn.ContainsKey(config.ActiveReplyPreset))
            {
                ImGui.SameLine();
                if (Theme.DangerButton("Delete this style##reply")) { ReplyStyles.Delete(config); changed = true; }
            }

            ImGui.InputText("New style name##reply", ref newReplyPreset, 40);
            if (Theme.PrimaryButton("Save as new style##reply") && ReplyStyles.SaveAs(config, newReplyPreset)) { newReplyPreset = ""; changed = true; }
        }

        Heading("Model");
        changed |= ModelInput(config.Reply);
        if (Foldout("Advanced")) changed |= DrawAdvanced(config.Reply, new Configuration().Reply);
        return changed;
    }

    private static bool ModelInput(AiOptions options)
    {
        var model = options.Model;
        if (!ImGui.InputText("Model ID", ref model, 100)) return false;
        options.Model = model.Trim();
        return true;
    }

    private static bool DrawAdvanced(AiOptions options, AiOptions defaults)
    {
        var changed = false;
        var temperature = options.Temperature;
        var topP = options.TopP;
        var maxTokens = options.MaxTokens;
        var frequency = options.FrequencyPenalty;
        var presence = options.PresencePenalty;

        if (ImGui.SliderFloat("Temperature", ref temperature, 0f, 2f)) { options.Temperature = Math.Clamp(temperature, 0f, 2f); changed = true; }
        if (ImGui.SliderFloat("Top P", ref topP, 0.05f, 1f)) { options.TopP = Math.Clamp(topP, 0.05f, 1f); changed = true; }
        if (ImGui.SliderInt("Max output tokens", ref maxTokens, 100, 2000)) { options.MaxTokens = Math.Clamp(maxTokens, 100, 2000); changed = true; }
        if (ImGui.SliderFloat("Frequency penalty", ref frequency, -2f, 2f)) { options.FrequencyPenalty = Math.Clamp(frequency, -2f, 2f); changed = true; }
        if (ImGui.SliderFloat("Presence penalty", ref presence, -2f, 2f)) { options.PresencePenalty = Math.Clamp(presence, -2f, 2f); changed = true; }

        var thinking = options.Thinking;
        if (ImGui.Checkbox("Thinking", ref thinking)) { options.Thinking = thinking; changed = true; }

        ImGui.BeginDisabled(!options.Thinking);
        if (ImGui.BeginCombo("Thinking effort", options.ReasoningEffort))
        {
            foreach (var effort in new[] { "minimal", "low", "medium", "high" })
            {
                if (ImGui.Selectable(effort, effort == options.ReasoningEffort)) { options.ReasoningEffort = effort; changed = true; }
            }

            ImGui.EndCombo();
        }

        ImGui.EndDisabled();

        if (ImGui.Button("Reset advanced settings"))
        {
            options.Temperature = defaults.Temperature;
            options.TopP = defaults.TopP;
            options.MaxTokens = defaults.MaxTokens;
            options.FrequencyPenalty = defaults.FrequencyPenalty;
            options.PresencePenalty = defaults.PresencePenalty;
            options.ReasoningEffort = defaults.ReasoningEffort;
            options.Thinking = defaults.Thinking;
            changed = true;
        }

        return changed;
    }

    private bool DrawLogsTab()
    {
        var changed = false;
        var save = config.SaveTellLogs;
        var remember = config.HistoryMessages;
        if (ImGui.Checkbox("Save tell and party logs", ref save)) { config.SaveTellLogs = save; changed = true; }
        if (ImGui.SliderInt("Messages AI remembers", ref remember, 0, 40)) { config.HistoryMessages = Math.Clamp(remember, 0, 40); changed = true; }

        if (Theme.Chip("Open the history browser")) OpenHistory();
        Theme.Hint("Sort everyone by when you last talked, and read, search or export any conversation.");

        Heading("Conversations");
        var players = history.RecentPlayers();
        if (players.Length == 0)
        {
            Theme.Hint("No logs yet. They start with your next tell or party message.");
            return changed;
        }

        if (!players.Contains(logPlayer)) logPlayer = players[0];
        if (ImGui.BeginCombo("Player or party", logPlayer))
        {
            foreach (var player in players)
            {
                if (ImGui.Selectable(player, player == logPlayer)) { logPlayer = player; logCount = 0; confirmDelete = false; }
            }

            ImGui.EndCombo();
        }

        // The newest part is enough here, and drawing a whole long log on every frame would slow the game down.
        const int most = 200;
        var total = history.Count(logPlayer);
        var lines = history.LastLines(logPlayer, most);
        if (total > most) Theme.Hint($"The newest {most} of {total:N0} messages. Open the history browser for all of them.");
        // A negative height fills the window, leaving room for the buttons.
        if (ImGui.BeginChild("##log", new Vector2(0, -46), true))
        {
            DrawConversation(lines, logPlayer, config.Messenger);
            if (total != logCount) { ImGui.SetScrollHereY(1f); logCount = total; }
        }

        ImGui.EndChild();

        var selected = logPlayer;
        if (Theme.PrimaryButton("Draft reply")) _ = Framework.RunOnFrameworkThread(() => RequestReply(selected));
        ImGui.SameLine();
        if (Theme.DangerButton(confirmDelete ? "Click again to delete" : "Delete this log"))
        {
            if (confirmDelete) { DeleteConversation(selected, false); logCount = 0; }
            confirmDelete = !confirmDelete;
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy folder path")) CopyText(history.Folder);
        return changed;
    }

    private static Vector4 MyColor => Theme.Cyan;
    private static Vector4 TimeColor => Theme.Dim;

    // Party members each get their own neon color; a tell partner gets the first one.
    private static readonly Vector4[] OtherColors =
    [
        Theme.Magenta, new(0.55f, 0.62f, 1f, 1f), Theme.Violet, new(0.35f, 0.95f, 0.80f, 1f),
        new(1f, 0.55f, 0.80f, 1f), new(0.45f, 0.80f, 1f, 1f), new(0.85f, 0.70f, 1f, 1f),
    ];

    private static void DrawConversation(string[] lines, string player, MessengerSettings clock)
    {
        var dl = ImGui.GetWindowDrawList();
        var colors = new Dictionary<string, Vector4>();
        var day = "";
        foreach (var line in lines)
        {
            if (ChatHistory.Parse(line, player) is not { } entry) continue;

            var date = entry.Time.Split(' ')[0];
            if (date != day)
            {
                day = date;
                DaySeparator(date);
            }

            var color = MyColor;
            if (!entry.Mine && !colors.TryGetValue(entry.Speaker, out color))
                color = colors[entry.Speaker] = OtherColors[colors.Count % OtherColors.Length];

            var top = ImGui.GetCursorScreenPos();
            Colored(color, entry.Mine ? "You" : entry.Speaker);
            ImGui.SameLine();
            Colored(TimeColor, Clock(entry.Time, clock));

            ImGui.Indent();
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(entry.Text);
            ImGui.PopTextWrapPos();
            ImGui.Unindent();

            // A colored bar down the left side groups each message with its speaker.
            var bottom = ImGui.GetCursorScreenPos();
            dl.AddRectFilled(new Vector2(top.X - 7f, top.Y + 1f), new Vector2(top.X - 5f, bottom.Y - 6f),
                Theme.U(Theme.A(color, 0.85f)), 1f, ImDrawFlags.None);
            ImGui.Spacing();
        }
    }

    /// <summary>A centered date with fading lines on both sides.</summary>
    private static void DaySeparator(string date)
    {
        var dl = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var size = ImGui.CalcTextSize(date);
        var lineWidth = (width - size.X) / 2f - 10f;
        if (lineWidth > 0)
        {
            var y = p.Y + size.Y / 2f;
            var clear = Theme.U(Theme.A(Theme.Violet, 0f));
            var solid = Theme.U(Theme.A(Theme.Violet, 0.7f));
            dl.AddRectFilledMultiColor(new Vector2(p.X, y), new Vector2(p.X + lineWidth, y + 1f), clear, solid, solid, clear);
            var right = p.X + width - lineWidth;
            dl.AddRectFilledMultiColor(new Vector2(right, y), new Vector2(right + lineWidth, y + 1f), solid, clear, clear, solid);
        }

        dl.AddText(new Vector2(p.X + (width - size.X) / 2f, p.Y), Theme.U(Theme.Dim), date);
        ImGui.Dummy(new Vector2(width, size.Y));
    }

    private static void Colored(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextUnformatted(text);
        ImGui.PopStyleColor();
    }

    private bool DrawUsageTab()
    {
        var today = usage.Today;
        var cardWidth = (ImGui.GetContentRegionAvail().X - 20f) / 3f;
        Theme.StatCard("Requests today", today.Requests.ToString("N0", CultureInfo.InvariantCulture), Theme.Cyan, cardWidth);
        ImGui.SameLine();
        Theme.StatCard("Tokens today", (today.InputTokens + today.OutputTokens).ToString("N0", CultureInfo.InvariantCulture), Theme.Violet, cardWidth);
        ImGui.SameLine();
        Theme.StatCard("Spend today", "$" + today.Cost.ToString("0.0000", CultureInfo.InvariantCulture), Theme.Magenta, cardWidth);

        Heading("Breakdown");
        if (ImGui.BeginTable("##usage", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg))
        {
            foreach (var column in new[] { "Period", "Requests", "Tokens in", "Tokens out", "Cost (USD)" }) ImGui.TableSetupColumn(column);
            ImGui.TableHeadersRow();
            Row("Last request", usage.Last);
            Row("This session", usage.Session);
            Row("Today", usage.Today);
            Row("All time", usage.Total);
            ImGui.EndTable();
        }

        Theme.Hint("Tokens as reported by the AI service. Only OpenRouter reports the cost; with other services it stays at 0.");
        if (ImGui.Button("Reset counter")) usage.Reset();
        return false;

        static void Row(string label, Usage u)
        {
            ImGui.TableNextRow();
            foreach (var cell in new[]
                     {
                         label, u.Requests.ToString(), u.InputTokens.ToString(), u.OutputTokens.ToString(),
                         u.Cost.ToString("0.000000", CultureInfo.InvariantCulture),
                     })
            {
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(cell);
            }
        }
    }

    private bool DrawLookTab()
    {
        var look = config.Look;
        var changed = false;

        Heading("Preset");
        if (ImGui.BeginCombo("Colors", look.Preset))
        {
            foreach (var (name, preset) in ThemeSettings.Presets)
            {
                if (!ImGui.Selectable(name, name == look.Preset)) continue;
                look.CopyFrom(preset);
                changed = true;
            }

            ImGui.EndCombo();
        }

        Heading("Your colors");
        changed |= Pick("Highlight", look.Highlight, hex => look.Highlight = hex);
        changed |= Pick("Secondary", look.Secondary, hex => look.Secondary = hex);
        changed |= Pick("Main", look.Main, hex => look.Main = hex);
        changed |= Pick("Alert", look.Alert, hex => look.Alert = hex);
        changed |= Pick("Background", look.Background, hex => look.Background = hex);
        Theme.Hint("Highlight is the bright accent. Main colors buttons and panels. Alert marks warnings and delete buttons.");

        if (changed)
        {
            Theme.Configure(look);
        }

        ImGui.Spacing();
        if (Theme.PrimaryButton("Reset to Neon")) { look.CopyFrom(ThemeSettings.Presets["Neon"]); Theme.Configure(look); changed = true; }
        return changed;

        bool Pick(string label, string hex, Action<string> set)
        {
            var color = Theme.FromHex(hex, Vector4.One);
            var rgb = new Vector3(color.X, color.Y, color.Z);
            if (!ImGui.ColorEdit3(label, ref rgb, ImGuiColorEditFlags.NoInputs)) return false;
            set(Theme.ToHex(rgb));
            look.Preset = "Custom";
            return true;
        }
    }

    private string guardTest = "";

    /// <summary>The "Game words" section of the Grammar tab.</summary>
    private bool DrawGameWords()
    {
        var changed = false;
        Heading("Game words");
        var protect = config.ProtectGameWords;
        if (ImGui.Checkbox("Keep game words, names and slang as they are", ref protect))
        {
            config.ProtectGameWords = protect;
            guardSignature = "";
            changed = true;
        }

        Theme.Hint("The AI is told this is FFXIV chat, and which words in your message must stay: slang like mit, LB or o7, " +
                   "game names, people's names and your own words. Checks without the AI skip them too.");
        ImGui.BeginDisabled(!config.ProtectGameWords);
        var gameData = config.ProtectGameData;
        if (ImGui.Checkbox("Names from the game", ref gameData)) { config.ProtectGameData = gameData; changed = true; }
        if (ImGui.IsItemHovered()) Theme.Tip("Places, duties, jobs, peoples, NPCs, enemies, items, mounts and minions");
        var contacts = config.ProtectContacts;
        if (ImGui.Checkbox("Names of the people I chat with, my party and me", ref contacts)) { config.ProtectContacts = contacts; changed = true; }
        var hide = config.HideChangedWords;
        if (ImGui.Checkbox("Hide suggestions that change a game word anyway", ref hide)) { config.HideChangedWords = hide; changed = true; }
        Theme.Hint("When every suggestion changes one, the AI is asked once more. A plural or capital letters don't count as a change.");

        var mine = config.IgnoredWords;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##mywords", "My words, comma separated: names, nicknames, slang...", ref mine, 4000)) { config.IgnoredWords = mine; changed = true; }
        Theme.Hint("My words are never changed. Right-click a change in \"Review changes\" to add your word from there.");

        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##guardtest", "Try it: type a message to see which words are kept", ref guardTest, 300);
        var guard = WordGuard.Current ?? WordGuard.Basic;
        if (guardTest.Trim().Length > 0)
        {
            var found = guard.Find(guardTest);
            Theme.Hint(found.Count > 0 ? "Kept as they are: " + string.Join(", ", found.Select(f => f.Text).Distinct(StringComparer.OrdinalIgnoreCase)) : "Nothing protected in that message.");
        }

        Theme.Hint(guardLoading ? "Loading the game's names..." : $"Knows {guard.Count:N0} words and names.");
        ImGui.EndDisabled();
        return changed;
    }

    private volatile bool connectionTesting;
    private volatile string connectionTest = "";

    /// <summary>Sends one tiny request with the grammar model and shows what came back.</summary>
    private void TestConnection()
    {
        connectionTesting = true;
        connectionTest = "";
        _ = Task.Run(async () =>
        {
            try
            {
                var answer = await Ai.TestAsync(http, config, unload.Token);
                connectionTest = $"Works. {config.Model} answered: {Short(answer)}";
            }
            catch (Exception e)
            {
                connectionTest = $"Failed: {e.Message}";
            }
            finally
            {
                connectionTesting = false;
            }
        });
    }

    private bool DrawConnectionTab()
    {
        var changed = false;
        var useAi = config.UseAi;
        if (ImGui.Checkbox("Use AI", ref useAi)) { config.UseAi = useAi; changed = true; }

        Heading("AI service");
        var provider = Providers.Get(config.Provider);
        var names = Providers.All.Select(p => p.Name).ToArray();
        var index = Array.FindIndex(Providers.All, p => p.Id == provider.Id);
        if (ImGui.Combo("Service", ref index, names, names.Length))
        {
            config.SwitchProvider(Providers.All[index].Id);
            provider = Providers.Get(config.Provider);
            connectionTest = "";
            changed = true;
        }

        if (provider.Note.Length > 0) Theme.Hint(provider.Note);
        if (provider.Id == Providers.CustomId)
        {
            var url = config.CustomUrl;
            if (ImGui.InputTextWithHint("Address", "https://example.com/v1", ref url, 300)) { config.CustomUrl = url.Trim(); changed = true; }
        }
        else
        {
            Theme.Hint($"Address: {provider.BaseUrl}");
        }

        if (provider.NeedsKey)
        {
            var key = config.ApiKey;
            if (ImGui.InputText("API key", ref key, 300, ImGuiInputTextFlags.Password)) { config.ApiKey = key.Trim(); changed = true; }
            if (provider.KeyPage.Length > 0) Theme.Hint($"Get a key at {provider.KeyPage}. Each service keeps its own key and models here.");
        }

        Theme.Hint($"Models in use: grammar \"{config.Model}\", replies \"{config.Reply.Model}\". Change them in the Grammar and Replies tabs." +
                   (provider.ExampleModel.Length > 0 ? $" Example for {provider.Name}: {provider.ExampleModel}." : ""));

        ImGui.BeginDisabled(connectionTesting);
        if (ImGui.Button(connectionTesting ? "Testing..." : "Test the connection")) TestConnection();
        ImGui.EndDisabled();
        if (connectionTest.Length > 0)
        {
            ImGui.SameLine();
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(connectionTest);
            ImGui.PopTextWrapPos();
        }

        Heading("Waiting");
        var seconds = config.TimeoutSeconds;
        if (ImGui.SliderInt("Timeout (seconds)", ref seconds, 5, 120)) { config.TimeoutSeconds = Math.Clamp(seconds, 5, 120); changed = true; }
        var retry = config.RetryOnTimeout;
        if (ImGui.Checkbox("Try once more if it times out or the server is busy", ref retry)) { config.RetryOnTimeout = retry; changed = true; }

        Heading("LanguageTool (grammar checks when AI is off)");
        var server = config.Server;
        var language = config.Language;
        if (ImGui.InputText("Server", ref server, 200)) { config.Server = server; changed = true; }
        if (ImGui.InputText("Language", ref language, 16)) { config.Language = language; changed = true; }
        Theme.Hint("Your own words to never change are in the Grammar tab, under \"Game words\".");

        ImGui.Spacing();
        Theme.Hint($"Checked text is sent to {Providers.Get(config.Provider).Name} (AI on) or the server above (AI off). LanguageTool: https://languagetool.org");
        return changed;
    }
}
