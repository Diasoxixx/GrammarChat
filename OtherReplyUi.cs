using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// Reply drafts for chats in other plugins. Press the reply shortcut in the plugin's message box. In AetherLove the open chat can
/// be read by itself; anywhere else, copy the message first. The draft shows next to the window, and a click puts it in the box.
/// Nothing is sent for you.
/// </summary>
public sealed partial class Plugin
{
    /// <summary>The most a drafted reply may take: AetherLove's match chat holds 500 letters.</summary>
    private const int OtherReplyBytes = 480;

    /// <summary>The box a reply is being asked for.</summary>
    private sealed class OtherAsk
    {
        public string WindowKey = "";
        public Vector2 Pos;
        public Vector2 Size;
        public uint InputId;
        public uint InputWindowId;
        public string BoxText = "";
        public ChatBox Box = new();
        /// <summary>The chat that was read, or null when you give the message yourself.</summary>
        public OtherChat? Chat;
        public string Said = "";
        public string Instruction = "";
        public string Note = "";
        public bool Focus = true;
    }

    private OtherAsk? otherAsk;

    /// <summary>The reply shortcut in another plugin's text box, or the Reply button beside it.</summary>
    private void StartOtherReply(OtherAsk ask)
    {
        if (externalBusy || boxJob != null) return;
        if (!config.UseAi || !Ai.Ready(config))
        {
            toast = new Toast("Reply drafts need the AI turned on and set up in the Connection tab.", ask.Pos, ask.Size, BoxKind.Plugin, 240);
            return;
        }

        ReadOtherChat(ask);
        externalPopup = null;
        if (ask.Chat != null && !config.AskBeforeReply) DraftOtherReply(ask, "");
        else otherAsk = ask;
    }

    /// <summary>Reads AetherLove's open chat when that is turned on, or else takes what you copied.</summary>
    private void ReadOtherChat(OtherAsk ask)
    {
        ask.Note = "";
        ask.Chat = null;
        if (config.ReadAetherLove && AetherLoveReader.IsWindow(ask.WindowKey))
        {
            ask.Chat = AetherLoveReader.Read(PluginInterface.GetType().Assembly, ask.BoxText, out var problem);
            if (ask.Chat != null) return;
            Log.Information("Could not read the AetherLove chat: {Problem}", problem);
            ask.Note = "Couldn't read this chat, so copy the message instead.";
        }

        if (ask.Said.Length == 0 && WinClipboard.TryGetText(out var copied) && copied != null)
            ask.Said = AnswerText.Fit(copied.Replace("\r\n", "\n"), OtherReply.MostCopied);
    }

    private void DrawOtherAsk()
    {
        if (otherAsk is not { } ask) return;
        var (pos, pivot) = PopupPlace(BoxKind.Plugin, ask.Pos, ask.Size);
        ImGui.SetNextWindowPos(pos, ImGuiCond.Appearing, pivot);
        if (ask.Focus) ImGui.SetNextWindowFocus();
        var shown = true;
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Cyan, 0.75f));
        var title = ask.Chat != null ? $"Reply to {Short(ask.Chat.With)}" : $"Reply in {Short(VisibleName(ask.WindowKey))}";
        if (ImGui.Begin($"{title}###GrammarChatOtherAsk", ref shown, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings))
        {
            ImGui.PushTextWrapPos(380f);
            if (ask.Note.Length > 0) ImGui.TextUnformatted(ask.Note);
            if (ask.Chat is { } chat)
            {
                var count = Math.Min(chat.Lines.Count, Math.Max(1, config.HistoryMessages));
                ImGui.TextUnformatted(count == 0 ? "No messages here yet: this will be your first one." : $"Uses the last {count} message{(count == 1 ? "" : "s")} of this chat.");
                if (count > 0 && ImGui.CollapsingHeader("See what is sent##otherSent"))
                {
                    var sent = OtherReply.Transcript(chat, count);
                    ImGui.InputTextMultiline("##otherShown", ref sent, MaxPromptBytes, new Vector2(360, 130), ImGuiInputTextFlags.ReadOnly);
                }
            }
            else
            {
                ImGui.TextUnformatted("What did they say? This starts with what you copied last:");
                ImGui.InputTextMultiline("##otherSaid", ref ask.Said, OtherReply.MostCopied, new Vector2(360, 80));
            }

            ImGui.PopTextWrapPos();
            if (AetherLoveReader.IsWindow(ask.WindowKey))
            {
                var read = config.ReadAetherLove;
                if (ImGui.Checkbox("Read my open AetherLove chat##otherRead", ref read))
                {
                    config.ReadAetherLove = read;
                    PluginInterface.SavePluginConfig(config);
                    ReadOtherChat(ask);
                }

                if (ImGui.IsItemHovered()) Theme.Tip($"The newest messages, also theirs, go to {Providers.Get(config.Provider).Name} when you ask for a draft. They are not saved.");
            }
            else
            {
                var marked = ChatBoxes.Find(config.ChatBoxes, ask.Box) != null;
                if (ImGui.Checkbox("This is a chat: show a Reply button here##otherMark", ref marked))
                {
                    ChatBoxes.Mark(config.ChatBoxes, ask.Box, marked);
                    PluginInterface.SavePluginConfig(config);
                }
            }

            ImGui.PushStyleColor(ImGuiCol.Text, Theme.Cyan);
            ImGui.TextUnformatted("HOW SHOULD I ANSWER?");
            ImGui.PopStyleColor();
            if (ask.Focus) { ImGui.SetKeyboardFocusHere(); ask.Focus = false; }
            ImGui.SetNextItemWidth(360);
            var send = ImGui.InputText("##otherInstruction", ref ask.Instruction, 1000, ImGuiInputTextFlags.EnterReturnsTrue);
            ReplyStyleCombo("##otherStyle", "Reply style: ", 220);

            string? choice = null;
            foreach (var (label, text) in QuickChoices)
            {
                if (Theme.Chip($"{label}##other")) choice = text;
                ImGui.SameLine();
            }

            ImGui.NewLine();
            ImGui.Separator();
            var typed = ask.Instruction.Trim();
            if (Theme.PrimaryButton("Draft reply##other") || send) choice = typed;
            ImGui.SameLine();
            if (ImGui.Button("Cancel##other")) shown = false;
            if (choice != null && !externalBusy)
            {
                if (ask.Chat == null && ask.Said.Trim().Length == 0 && choice.Length == 0) ask.Note = "Copy their message first, or say what to write.";
                else
                {
                    // A quick button keeps anything you typed as extra detail.
                    DraftOtherReply(ask, typed.Length > 0 && choice != typed ? $"{choice} {typed}" : choice);
                    shown = false;
                }
            }

            Theme.InnerGlow(true, 10f);
        }

        ImGui.End();
        ImGui.PopStyleColor();
        if (!shown) otherAsk = null;
    }

    private void DraftOtherReply(OtherAsk ask, string instruction)
    {
        var request = ask.Chat is { } chat
            ? OtherReply.FromChat(chat, config.HistoryMessages, instruction)
            : OtherReply.FromText(ask.Said, instruction);
        var seed = new ExternalPopup(BoxKind.Plugin, null, ask.WindowKey, VisibleName(ask.WindowKey), ask.BoxText, "", ask.Pos, ask.Size,
            [], "Drafting a reply...", ask.InputId, ask.InputWindowId, IsReply: true);
        externalBusy = true;
        externalPopup = seed;
        var generation = ++popupGeneration;
        var cancel = externalCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        _ = Task.Run(async () =>
        {
            try
            {
                var reply = await Ai.ReplyAsync(http, config, request, OtherReplyBytes, cancel.Token).ConfigureAwait(false);
                if (generation != popupGeneration) return; // You closed it.
                externalPopup = seed with { Options = [reply], Status = "Click it to put it in the box, in place of what is there. You send it yourself." };
            }
            catch (Exception) when (cancel.IsCancellationRequested)
            {
                // You closed it, or the plugin is closing.
            }
            catch (Exception e)
            {
                Log.Warning(e, "Reply draft for another plugin failed");
                if (generation == popupGeneration) externalPopup = seed with { Status = $"Reply failed: {e.Message}" };
            }
            finally
            {
                externalBusy = false;
            }
        });
    }

    private void CloseReplyPopup()
    {
        popupGeneration++;
        externalCancel?.Cancel();
        externalPopup = null;
    }
}
