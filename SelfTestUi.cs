using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;

namespace GrammarChat;

/// <summary>
/// The Self-test page: shows live whether the parts that depend on the game, the microphone and the AI service work, and makes
/// a report to pass on. Nothing is sent to chat.
/// </summary>
public sealed partial class Plugin
{
    private const string SelfTestPage = "Self-test";

    /// <summary>How often each part that runs every frame failed in a row, and with what.</summary>
    private sealed class StepState
    {
        public int Fails;
        public string Error = "";
    }

    private const int StepGivesUp = 20;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, StepState> stepStates = new();

    /// <summary>Runs one part. If a game update breaks it, the other parts keep working, and it is left out until the next start.</summary>
    private void Safely(string name, Action step)
    {
        var state = stepStates.GetOrAdd(name, _ => new StepState());
        if (state.Fails >= StepGivesUp) return;
        try
        {
            step();
            state.Fails = 0;
        }
        catch (Exception e)
        {
            if (state.Fails++ == 0) Log.Warning(e, "{Part} failed", name);
            state.Error = e.GetType().Name;
            if (state.Fails == StepGivesUp) Log.Error(e, "{Part} keeps failing, so it is off until the plugin starts again", name);
        }
    }

    // ---- What the game shows, read on the game thread while the page is open ----

    private volatile List<TestLine> gameTests = [];
    private long gameTestsAt;
    private int chatHeard;
    private bool sawTyping, sawCheckKey;
    private int channelsSeen;
    private string channelLast = "";

    private void SelfTestStep()
    {
        if (!open || settingsPage != SelfTestPage) return;
        if (updateKeys.Pressed(HotkeyAction.Check) || drawKeys.Pressed(HotkeyAction.Check)) sawCheckKey = true;
        var now = Environment.TickCount64;
        if (now - gameTestsAt < 200) return;
        gameTestsAt = now;

        var lines = new List<TestLine>();
        var loggedIn = ClientState.IsLoggedIn;
        lines.Add(new TestLine("Character", loggedIn ? TestState.Works : TestState.Waiting, loggedIn ? "Logged in" : "Log in first", loggedIn ? "logged in" : "not logged in"));

        var text = chatBar.Read();
        lines.Add(new TestLine("Read the chat bar", text == null ? loggedIn ? TestState.Problem : TestState.Waiting : TestState.Works,
            text == null ? "Can't read it (it may hold an item link or auto-translate)" : text.Length == 0 ? "Empty. Type something in it" : $"\"{Short(text)}\"",
            text == null ? "not readable" : $"{text.Length} characters"));

        sawTyping |= chatBar.ReadTyping() is { Length: > 0 };
        lines.Add(new TestLine("Notice typing", sawTyping ? TestState.Works : TestState.Waiting, sawTyping ? "Seen" : "Type in the chat bar", sawTyping ? "seen" : ""));
        lines.Add(new TestLine("Shortcut keys", sawCheckKey ? TestState.Works : TestState.Waiting,
            sawCheckKey ? "Seen" : $"Press {KeyLabel(HotkeyAction.Check)}", sawCheckKey ? "seen" : ""));

        var place = chatBar.Position();
        lines.Add(new TestLine("Place of the chat bar", place is { } p && p != Vector2.Zero ? TestState.Works : loggedIn ? TestState.Problem : TestState.Waiting,
            place is { } at ? $"{at.X:0}, {at.Y:0}" : "Not found", place is { } where ? $"{where.X:0}, {where.Y:0}" : "not found"));

        lines.Add(ChannelTest(loggedIn));
        lines.Add(new TestLine("Hear messages", chatHeard > 0 ? TestState.Works : TestState.Waiting,
            chatHeard > 0 ? $"{chatHeard:N0} tells and channel messages since the start" : "Wait for a tell or a channel message", $"{chatHeard}"));

        foreach (var (name, state) in stepStates.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            if (state.Error.Length == 0) continue;
            var off = state.Fails >= StepGivesUp;
            lines.Add(new TestLine(name, TestState.Problem, $"Failed ({state.Error})" + (off ? ", so it is off until the next start" : ""), $"{state.Error}{(off ? ", off" : "")}"));
        }

        gameTests = lines;
    }

    /// <summary>The channel the bar is set to, with the game's own number for it, since that is what an update may change.</summary>
    private unsafe TestLine ChannelTest(bool loggedIn)
    {
        var shell = RaptureShellModule.Instance();
        var number = shell == null ? -1 : (int)shell->ChatType;
        var chat = CurrentChat();
        var tell = chat?.Contains('@') == true;
        if (loggedIn && $"{number}{tell}" is var seen && seen != channelLast) { channelLast = seen; channelsSeen++; }
        var name = chat == null ? "unknown" : tell ? "a tell" : ContactLabel(chat);
        // On a tell with nobody picked yet, there is no one to name.
        var state = !loggedIn ? TestState.Waiting : chat != null ? TestState.Works : number == 0 ? TestState.Waiting : TestState.Problem;
        return new TestLine("Channel of the chat bar", state,
            (tell ? $"Tell to {chat}" : name) + $" (number {number}). Is that right? Switch the channel to try others", $"number {number} = {name}, {channelsSeen} tried");
    }

    // ---- Tests you start ----

    private volatile string micTest = "", logTest = "", writeTest = "", soundTest = "";
    private volatile bool micTesting;

    private void TestMic()
    {
        if (micTesting || voiceState != VoiceState.Idle) return;
        micTesting = true;
        micTest = "";
        _ = Task.Run(async () =>
        {
            try
            {
                using var recorder = new Mic();
                if (recorder.Start(config.VoiceDevice) is { } error) { micTest = error; return; }
                await Task.Delay(3000, unload.Token).ConfigureAwait(false);
                var peak = recorder.Peak;
                micTest = peak >= 0.03f ? $"Works, it heard you (loudest {peak:P0})" : $"It recorded, but heard nothing (loudest {peak:P0})";
            }
            catch (Exception e)
            {
                micTest = $"Failed ({e.GetType().Name})";
            }
            finally
            {
                micTesting = false;
            }
        });
    }

    private void TestLogs()
    {
        try
        {
            Directory.CreateDirectory(history.Folder);
            var file = Path.Combine(history.Folder, "self-test.tmp");
            File.WriteAllText(file, "test");
            var same = File.ReadAllText(file) == "test";
            File.Delete(file);
            logTest = same ? $"Works, {history.Players().Length:N0} logs" : "Failed: it reads back differently";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            logTest = $"Failed ({e.GetType().Name})";
        }
    }

    /// <summary>Puts a word in the empty chat bar, reads it back and takes it out again. It is never sent.</summary>
    private void TestWrite()
    {
        const string word = "self-test";
        _ = Framework.RunOnFrameworkThread(() =>
        {
            if (chatBar.Read() != "") { writeTest = "Clear the chat bar first"; return; }
            WriteToChatBar(word);
            _ = Framework.RunOnTick(() =>
            {
                var read = chatBar.Read();
                writeTest = read == word ? "Works" : "Failed: the text did not arrive";
                if (read == word) WriteToChatBar("");
            }, delayTicks: 40);
        });
    }

    private void TestSound()
    {
        _ = Framework.RunOnFrameworkThread(() =>
        {
            UIGlobals.PlayChatSoundEffect(6);
            ChatGui.Print("This is how a reminder looks. Only you see it.", "Grammar Chat - Reminder");
        });
        soundTest = "You should hear a sound and see a line in your chat";
    }

    private static TestState StateOf(string result) => result.Length == 0 ? TestState.Waiting : result.StartsWith("Works", StringComparison.Ordinal) ? TestState.Works : TestState.Problem;

    private List<TestLine> OwnTests()
    {
        var ai = connectionTest;
        return
        [
            new("Write in the chat bar", writeTest.StartsWith("Clear", StringComparison.Ordinal) ? TestState.Waiting : StateOf(writeTest), writeTest, writeTest),
            new("Chat logs", StateOf(logTest), logTest, logTest),
            new("Microphone", StateOf(micTest), micTesting ? "Say something..." : micTest, micTest),
            new("AI service", StateOf(ai), connectionTesting ? "Asking..." : ai,
                ai.Length == 0 ? "" : $"{Providers.Get(config.Provider).Name}, {(StateOf(ai) == TestState.Works ? "works" : SelfTest.SafeError(ai))}"),
            new("Sound and private chat line", soundTest.Length > 0 ? TestState.Works : TestState.Waiting, soundTest, soundTest.Length > 0 ? "played" : ""),
        ];
    }

    private IEnumerable<string> TurnedOn()
    {
        (string Name, bool On)[] all =
        [
            ("AI", config.UseAi), ("live check", config.UseAi ? config.AutoCheckAi : config.AutoCheck), ("autocorrect", config.AutocorrectTyping),
            ("capital first letter", config.CapitalizeFirstLetter), ("messenger", config.Messenger.Enabled), ("tabs", config.Messenger.Tabbed),
            ("chat logs", config.SaveTellLogs), ("wrong chat warning", config.WrongChatWarning), ("tone check", config.ToneCheck),
            ("friend memory", config.FriendMemory), ("catch me up", config.CatchUp), ("voice typing", config.VoiceTyping),
            ("find plans", config.FindPlans), ("say hello", config.SayHello), ("my mistakes", config.TrackMistakes),
        ];
        return all.Where(a => a.On).Select(a => a.Name);
    }

    private bool DrawSelfTestPage()
    {
        Theme.Hint("Checks the parts that depend on your game, your microphone and your AI service. Nothing is sent to chat.");
        Heading("In the game");
        if (gameTests.Count == 0) Theme.Hint("Reading...");
        foreach (var line in gameTests) DrawTestLine(line);

        Heading("Try these");
        var own = OwnTests();
        Action[] run = [TestWrite, TestLogs, TestMic, TestConnection, TestSound];
        string[] tips =
        [
            "Puts a word in your empty chat bar and takes it out again. It is not sent.", "Writes a small file in your logs folder and deletes it.",
            "Listens for 3 seconds. The recording stays on your PC and is thrown away.", "Sends one tiny question to your AI service, for almost no credit.",
            "Plays the reminder sound and prints a line only you see.",
        ];
        for (var i = 0; i < own.Count; i++)
        {
            ImGui.BeginDisabled((i == 2 && micTesting) || (i == 3 && (connectionTesting || !Ai.Ready(config))));
            if (Theme.Quiet($"Test##self{i}")) run[i]();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered()) Theme.Tip(tips[i]);
            ImGui.SameLine();
            DrawTestLine(own[i]);
        }

        ImGui.Spacing();
        if (Theme.PrimaryButton("Copy report"))
        {
            var version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "";
            selfTestNote = CopyText(SelfTest.Report(version, gameTests.Concat(own), TurnedOn())) ? "Copied. Paste it where you want to share it." : "Could not copy. Try again.";
        }

        Theme.Hint(selfTestNote.Length > 0 ? selfTestNote : "The report has no names, messages or keys in it.");
        return false;
    }

    private string selfTestNote = "";

    private static void DrawTestLine(TestLine line)
    {
        ImGui.AlignTextToFramePadding();
        var (mark, color) = line.State switch { TestState.Works => ("OK", Theme.Cyan), TestState.Problem => ("Problem", Theme.Magenta), _ => ("Waiting", Theme.Dim) };
        Colored(color, mark);
        ImGui.SameLine();
        ImGui.TextUnformatted(line.Name);
        if (line.Shown.Length == 0) return;
        ImGui.Indent();
        ImGui.PushStyleColor(ImGuiCol.Text, Theme.Dim);
        ImGui.TextWrapped(line.Shown);
        ImGui.PopStyleColor();
        ImGui.Unindent();
    }
}
