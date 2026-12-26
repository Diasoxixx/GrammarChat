using System.Numerics;
using System.Text;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>
/// Voice typing: hold the voice key and speak. When you let go, what you said is written down by a speech-to-text
/// service and typed where you are typing (chat bar, messenger, another plugin's box or a game box), like real typing.
/// Nothing is sent to chat for you.
/// </summary>
public sealed partial class Plugin
{
    private enum VoiceState { Idle, Listening, Writing, Typing }

    private Mic? mic;
    private volatile VoiceState voiceState;
    private long voiceStartedAt;
    private volatile string? voiceHeard;
    private string voiceMessage = "";
    private long voiceMessageUntil;
    private string lastHeard = "";
    private CancellationTokenSource? voiceCancel;
    private const double MaxSeconds = 60;

    /// <summary>Every frame: starts listening when the key goes down, stops when it is let go, then types what was heard.</summary>
    private void StepVoice()
    {
        switch (voiceState)
        {
            case VoiceState.Idle:
                if (config.VoiceTyping && drawKeys.Pressed(HotkeyAction.Voice)) StartListening();
                break;

            case VoiceState.Listening:
                var seconds = (Environment.TickCount64 - voiceStartedAt) / 1000.0;
                if (!drawKeys.Down(HotkeyAction.Voice) || seconds >= MaxSeconds || !config.VoiceTyping) StopListening(seconds);
                break;

            case VoiceState.Typing:
                TypeHeard();
                break;
        }

        DrawVoice();
    }

    private void StartListening()
    {
        mic?.Dispose();
        mic = new Mic();
        if (mic.Start(config.VoiceDevice) is { } error)
        {
            mic = null;
            SayVoice(error);
            return;
        }

        voiceStartedAt = Environment.TickCount64;
        voiceState = VoiceState.Listening;
    }

    private void StopListening(double seconds)
    {
        var recorder = mic;
        mic = null;
        if (recorder == null)
        {
            voiceState = VoiceState.Idle;
            return;
        }

        var peak = recorder.Peak;
        var wav = recorder.Stop();
        if (seconds < 0.4)
        {
            voiceState = VoiceState.Idle;
            SayVoice($"Hold {KeyLabel(HotkeyAction.Voice)} while you speak.");
            return;
        }

        // Nothing louder than a whisper of background noise: don't send it (it would only come back as made-up words).
        if (peak < 0.03f)
        {
            voiceState = VoiceState.Idle;
            SayVoice("I didn't hear anything. Check the microphone in the Smart tab.");
            return;
        }

        voiceState = VoiceState.Writing;
        voiceCancel?.Cancel();
        var cancel = voiceCancel = CancellationTokenSource.CreateLinkedTokenSource(unload.Token);
        var hint = Dictation.Hint(config.IgnoredWords.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Concat(guardPeople));
        _ = Task.Run(async () =>
        {
            try
            {
                var text = await Dictation.TranscribeAsync(http, config, wav, hint, cancel.Token).ConfigureAwait(false);
                if (Dictation.IsNoise(text, peak))
                {
                    voiceState = VoiceState.Idle;
                    SayVoice("I couldn't make out any words.");
                    return;
                }

                lastHeard = text;
                voiceHeard = text;
                voiceState = VoiceState.Typing;
            }
            catch (Exception e) when (!cancel.IsCancellationRequested)
            {
                Log.Warning(e, "Voice typing failed");
                voiceState = VoiceState.Idle;
                SayVoice($"Voice typing failed: {e.Message}");
            }
        });
    }

    /// <summary>
    /// Types what was heard into the box that has the focus, after you have let go of Ctrl, Shift and Alt.
    /// When nothing is taking typing (or the game isn't in front), it goes on the clipboard instead.
    /// </summary>
    private void TypeHeard()
    {
        if (voiceHeard is not { } text)
        {
            voiceState = VoiceState.Idle;
            return;
        }

        if (KeyDown(Hotkeys.ControlKey) || KeyDown(Hotkeys.ShiftKey) || KeyDown(Hotkeys.AltKey)) return;
        voiceHeard = null;
        voiceState = VoiceState.Idle;

        if (!GameFocused())
        {
            CopyHeard(text);
            return;
        }

        if (ImGui.GetIO().WantTextInput)
        {
            // A messenger window or another plugin's box: type after what it holds.
            Keyboard.Send(new TextEdit(0, Dictation.JoinAfter(ActiveBoxText(), text)));
            if (config.VoiceCheckAfter) checkAtFrame = ImGui.GetFrameCount() + 6;
            return;
        }

        _ = Framework.RunOnFrameworkThread(() =>
        {
            if (!NativeInput.Typing())
            {
                // Not typing anywhere: put it in the chat bar.
                var current = chatBar.Read() ?? "";
                var full = current + Dictation.JoinAfter(current, text);
                if (Encoding.UTF8.GetByteCount(full) > MaxChatBytes)
                {
                    CopyHeard(text);
                    return;
                }

                WriteToChatBar(full);
                SayVoice("Put in the chat bar.");
                return;
            }

            var existing = chatBar.ReadTyping() ?? NativeInput.Focused()?.Text ?? "";
            Keyboard.Send(new TextEdit(0, Dictation.JoinAfter(existing, text)));
            if (config.VoiceCheckAfter) checkSoon = true; // Picked up by the next drawn frame.
        });
    }

    private void CopyHeard(string text)
    {
        SayVoice(CopyText(text)
            ? "Copied what you said. Paste it where you want it."
            : "Couldn't copy what you said. It's under \"Last heard\" in the Smart tab.");
    }

    /// <summary>The text of the ImGui box you are typing in (read only), to know whether a space is needed first.</summary>
    private static unsafe string ActiveBoxText()
    {
        var context = ImGui.GetCurrentContext();
        if (context.IsNull || context.ActiveId == 0) return "";
        var state = ImGuiP.GetInputTextState(context.ActiveId);
        if (state.IsNull || !state.TextAIsValid || state.TextA.Data == null) return "";
        return Encoding.UTF8.GetString((byte*)state.TextA.Data, Math.Clamp(state.CurLenA, 0, 4000));
    }

    private void SayVoice(string message)
    {
        voiceMessage = message;
        voiceMessageUntil = Environment.TickCount64 + 4000;
    }

    /// <summary>A small window at the top of the screen while listening and writing, and for short notes after.</summary>
    private void DrawVoice()
    {
        var state = voiceState;
        var note = Environment.TickCount64 < voiceMessageUntil ? voiceMessage : "";
        if (state is VoiceState.Idle or VoiceState.Typing && note.Length == 0) return;

        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + new Vector2(viewport.Size.X / 2, 60), ImGuiCond.Always, new Vector2(0.5f, 0));
        ImGui.SetNextWindowSizeConstraints(new Vector2(240, 0), new Vector2(460, float.MaxValue));
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(state == VoiceState.Listening ? Theme.Magenta : Theme.Cyan, 0.8f));
        if (ImGui.Begin("##GrammarChatVoice", PopupFlags | ImGuiWindowFlags.NoInputs))
        {
            if (state == VoiceState.Listening && mic is { } recorder)
            {
                var seconds = (Environment.TickCount64 - voiceStartedAt) / 1000.0;
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Magenta);
                ImGui.TextUnformatted($"Listening...  {seconds:0.0} s");
                ImGui.PopStyleColor();
                ImGui.SameLine();
                ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
                ImGui.TextUnformatted($"let go of {KeyLabel(HotkeyAction.Voice)} to stop");
                ImGui.PopStyleColor();
                ImGui.PushStyleColor(ImGuiCol.PlotHistogram, Theme.Cyan);
                ImGui.ProgressBar(Math.Clamp(recorder.Level * 3f, 0f, 1f), new Vector2(-1, 6), "");
                ImGui.PopStyleColor();
            }
            else if (state == VoiceState.Writing)
            {
                ImGui.TextUnformatted("Writing down what you said...");
            }
            else
            {
                ImGui.PushTextWrapPos(440f);
                ImGui.TextUnformatted(note);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.End();
        ImGui.PopStyleColor();
    }

    private void StopVoice()
    {
        voiceCancel?.Cancel();
        mic?.Dispose();
        mic = null;
    }

    // ---- Settings (Smart tab) ------------------------------------------------------------------------------------

    private List<string>? micNames;

    private bool DrawVoiceSettings()
    {
        var changed = false;
        Heading("Voice typing");
        var on = config.VoiceTyping;
        if (ImGui.Checkbox($"Hold {KeyLabel(HotkeyAction.Voice)} and speak to type", ref on)) { config.VoiceTyping = on; changed = true; }
        Theme.Hint("Let go and what you said is typed where you are typing: the chat bar, a messenger window, another plugin's box or a game box. " +
                   "Your voice clip goes to the speech-to-text service below, only while you hold the key. Change the key in the Keys tab.");

        ImGui.BeginDisabled(!config.VoiceTyping);
        var service = Dictation.Get(config.VoiceService);
        var names = Dictation.All.Select(s => s.Name).ToArray();
        var index = Array.FindIndex(Dictation.All, s => s.Id == service.Id);
        if (ImGui.Combo("Speech-to-text service", ref index, names, names.Length)) { config.VoiceService = Dictation.All[index].Id; changed = true; }
        service = Dictation.Get(config.VoiceService);
        if (service.Note.Length > 0) Theme.Hint(service.Note);
        if (service.Id == Dictation.CustomId)
        {
            var url = config.VoiceUrl;
            if (ImGui.InputTextWithHint("Address##voiceurl", "http://localhost:8080/v1", ref url, 300)) { config.VoiceUrl = url.Trim(); changed = true; }
        }

        var key = config.VoiceApiKey;
        if (ImGui.InputTextWithHint("Key##voicekey", "Empty: the key saved for this service in Connection", ref key, 300, ImGuiInputTextFlags.Password))
        {
            config.VoiceApiKey = key.Trim();
            changed = true;
        }

        if (service.KeyPage.Length > 0) Theme.Hint($"Get a key at {service.KeyPage}." + (Dictation.Key(config).Length > 0 ? " A key is set." : " No key yet."));

        var model = config.VoiceModel;
        if (ImGui.InputTextWithHint("Model##voicemodel", service.Model, ref model, 100)) { config.VoiceModel = model.Trim(); changed = true; }
        var language = config.VoiceLanguage;
        if (ImGui.InputTextWithHint("Language##voicelang", "Empty: worked out by itself. Or en, fr, de, ja...", ref language, 10)) { config.VoiceLanguage = language.Trim(); changed = true; }

        micNames ??= Mic.Devices();
        var mics = new[] { "Windows default" }.Concat(micNames).ToArray();
        var device = Math.Clamp(config.VoiceDevice + 1, 0, mics.Length - 1);
        if (ImGui.Combo("Microphone", ref device, mics, mics.Length)) { config.VoiceDevice = device - 1; changed = true; }
        ImGui.SameLine();
        if (Theme.Quiet("Refresh##mics")) micNames = null;

        var after = config.VoiceCheckAfter;
        if (ImGui.Checkbox("Check grammar right after", ref after)) { config.VoiceCheckAfter = after; changed = true; }
        Theme.Hint(lastHeard.Length > 0 ? $"Last heard: \"{lastHeard}\"" : "Try it: click into a text box, hold the key and say something.");
        ImGui.EndDisabled();
        return changed;
    }
}
