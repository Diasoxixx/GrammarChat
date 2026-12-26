using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace GrammarChat;

/// <summary>
/// Reminders for plans made in chat: offered on the Today page, or set by you, and said on your screen a little before.
/// Worked out on your PC without the AI. Nobody else sees them, and nothing is sent.
/// </summary>
public sealed partial class Plugin
{
    private ReminderList? reminderStore;
    private long remindersAt;
    private readonly List<Reminder> remindersShown = [];
    private bool reminderFocus;
    private string reminderText = "", reminderWhen = "", reminderPlayer = "";
    private bool reminderOpen;
    private volatile List<Plan> plans = [];

    private ReminderList Reminders => reminderStore ??= new ReminderList(RemindersFile);
    private static string RemindersFile => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "reminders.json");

    private static TimeSpan LocalOffset(DateTime time) => TimeZoneInfo.Local.GetUtcOffset(time);

    /// <summary>Every few seconds: is it time for one?</summary>
    private void StepReminders()
    {
        var now = Environment.TickCount64;
        if (remindersAt != 0 && now - remindersAt < 5000) return;
        remindersAt = now;
        foreach (var reminder in Reminders.Due(DateTime.Now))
        {
            remindersShown.Remove(reminder);
            remindersShown.Add(reminder);
            if (config.ReminderInChat) ChatGui.Print($"{reminder.Text} ({HappensAt(reminder)})", "Grammar Chat - Reminder");
            if (config.ReminderSound) UIGlobals.PlayChatSoundEffect(6);
        }
    }

    /// <summary>"in 10 minutes, 20:00", "now, 20:00" or "2 hours ago, 18:00".</summary>
    private string HappensAt(Reminder reminder)
    {
        if (Today.When(reminder.When) is not { } when) return reminder.When;
        var left = when - DateTime.Now;
        var clock = Clock(reminder.When[..16], config.Messenger);
        if (left.TotalMinutes <= -1) return $"{Ago(-left)}, {clock}";
        var minutes = (int)Math.Round(left.TotalMinutes);
        if (minutes < 1) return $"now, {clock}";
        if (minutes < 60) return $"in {minutes} minute{(minutes == 1 ? "" : "s")}, {clock}";
        return $"{DayName(when)} {clock}";
    }

    private static string DayName(DateTime when)
    {
        var days = (when.Date - DateTime.Now.Date).Days;
        return days switch
        {
            0 => "today",
            1 => "tomorrow",
            < 7 and > 1 => when.ToString("dddd", CultureInfo.InvariantCulture),
            _ => when.ToString("ddd d MMM", CultureInfo.InvariantCulture),
        };
    }

    // ---- The window that says it ----

    private void DrawReminderPopup()
    {
        if (remindersShown.Count == 0) return;
        var screen = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(screen.Pos + new Vector2(screen.Size.X / 2f, 150f), ImGuiCond.Appearing, new Vector2(0.5f, 0f));
        ImGui.SetNextWindowSize(new Vector2(380, 0), ImGuiCond.Always);
        using var theme = Theme.Push();
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.A(Theme.Magenta, 0.75f));
        var keep = true;
        // It must never take the keyboard from what you are typing.
        if (ImGui.Begin("Reminder###GrammarChatReminder", ref keep, ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings))
        {
            foreach (var (reminder, index) in remindersShown.ToArray().Select((r, i) => (r, i)))
            {
                ImGui.TextWrapped(reminder.Text);
                Colored(Theme.Cyan, HappensAt(reminder));
                if (reminder.Player.Length > 0)
                {
                    ImGui.SameLine();
                    Colored(Theme.Dim, ShortName(ContactLabel(reminder.Player)));
                }

                if (Theme.PrimaryButton($"Done##rem{index}"))
                {
                    remindersShown.Remove(reminder);
                    Reminders.Remove(reminder);
                }

                ImGui.SameLine();
                if (Theme.Quiet($"In 10 minutes##rem{index}"))
                {
                    remindersShown.Remove(reminder);
                    Reminders.Snooze(reminder, DateTime.Now.AddMinutes(10));
                }

                if (reminder.Player.Length > 0 && config.Messenger.Enabled)
                {
                    ImGui.SameLine();
                    if (Theme.Quiet($"Open chat##rem{index}")) OpenConversation(reminder.Player);
                }

                ImGui.Dummy(new Vector2(0f, 4f));
            }

            Theme.InnerGlow(false);
        }

        ImGui.End();
        ImGui.PopStyleColor();
        // Closed: they stay on the Today page until you tick them off.
        if (!keep) remindersShown.Clear();
    }

    // ---- The Today page ----

    /// <summary>Opens the small form on the Today page, filled in.</summary>
    private void NewReminder(string text, string player, DateTime? when)
    {
        reminderOpen = reminderFocus = true;
        // Changing one, and then making another, must not replace the first.
        reminderEditing = null;
        reminderPlan = null;
        reminderText = text.Length > 180 ? text[..180] : text;
        reminderPlayer = player;
        reminderWhen = when?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";
        open = true;
        GoToPage(TodayPage);
    }

    private void DrawPlans()
    {
        var reminders = Reminders.Items;
        var found = config.FindPlans ? plans.Where(p => p.When > DateTime.Now && !Reminders.Knows(p)).Take(5).ToList() : [];
        Heading("Plans and reminders");
        foreach (var (reminder, index) in reminders.ToArray().Select((r, i) => (r, i)))
        {
            Colored(Theme.Cyan, HappensAt(reminder));
            if (reminder.Player.Length > 0)
            {
                ImGui.SameLine();
                Colored(Theme.Dim, ShortName(ContactLabel(reminder.Player)));
            }

            ImGui.TextWrapped(reminder.Text);
            if (Theme.Quiet($"Done##reminder{index}"))
            {
                remindersShown.Remove(reminder);
                Reminders.Remove(reminder);
            }

            ImGui.SameLine();
            if (Theme.Quiet($"Change##reminder{index}"))
            {
                NewReminder(reminder.Text, reminder.Player, Today.When(reminder.When));
                reminderEditing = reminder;
            }

            ImGui.Dummy(new Vector2(0f, 4f));
        }

        foreach (var plan in found)
        {
            Colored(Theme.Violet, $"{DayName(plan.When)} {Clock(ChatHistory.Stamp(plan.When)[..16], config.Messenger)}?");
            ImGui.SameLine();
            Colored(Theme.Dim, plan.Entry.Mine ? $"You to {ShortName(ContactLabel(plan.Player))}" : ShortName(plan.Entry.Speaker));
            ImGui.TextWrapped(plan.Entry.Text);
            if (Theme.PrimaryButton($"Remind me##plan{plan.Id}")) Reminders.Add(plan.Entry.Text, plan.When, plan.Player, config.ReminderMinutes, DateTime.Now);
            if (ImGui.IsItemHovered()) Theme.Tip(config.ReminderMinutes > 0 ? $"{config.ReminderMinutes} minutes before" : "When it starts");
            ImGui.SameLine();
            if (Theme.Quiet($"Another time##plan{plan.Id}"))
            {
                NewReminder(plan.Entry.Text, plan.Player, plan.When);
                reminderPlan = plan;
            }

            ImGui.SameLine();
            if (Theme.Quiet($"No##plan{plan.Id}")) Reminders.Skip(plan);
            ImGui.Dummy(new Vector2(0f, 4f));
        }

        if (reminderOpen) DrawReminderForm();
        else if (Theme.Quiet("New reminder##newReminder")) NewReminder("", "", null);
    }

    /// <summary>The reminder being changed, or the plan being given another time.</summary>
    private Reminder? reminderEditing;
    private Plan? reminderPlan;

    private void DrawReminderForm()
    {
        if (reminderFocus) { ImGui.SetKeyboardFocusHere(); reminderFocus = false; }
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##reminderText", "What? e.g. raid with Aya", ref reminderText, 600);
        ImGui.SetNextItemWidth(-1);
        var enter = ImGui.InputTextWithHint("##reminderWhen", "When? e.g. tomorrow 20:00, friday 8pm, in 45 min, 19:00 ST", ref reminderWhen, 60, ImGuiInputTextFlags.EnterReturnsTrue);
        var now = DateTime.Now;
        var when = PlanTime.Find(reminderWhen, now, LocalOffset(now));
        if (when is { } moment) Colored(Theme.Cyan, $"{moment.ToString("dddd d MMMM", CultureInfo.InvariantCulture)}, {Clock(ChatHistory.Stamp(moment)[..16], config.Messenger)}");
        else Theme.Hint(reminderWhen.Trim().Length == 0 ? "ST is the game's server time." : "I can't read that time. Try \"tomorrow 20:00\".");

        ImGui.BeginDisabled(when == null || reminderText.Trim().Length == 0);
        if ((Theme.PrimaryButton("Save##reminder") || enter) && when is { } at && reminderText.Trim().Length > 0)
        {
            if (reminderEditing is { } old)
            {
                remindersShown.Remove(old);
                Reminders.Remove(old);
            }

            if (reminderPlan is { } plan) Reminders.Skip(plan);
            Reminders.Add(reminderText, at, reminderPlayer, config.ReminderMinutes, now);
            (reminderEditing, reminderPlan) = (null, null);
            reminderOpen = false;
        }

        ImGui.EndDisabled();
        ImGui.SameLine();
        if (Theme.Quiet("Cancel##reminder")) { reminderOpen = false; reminderEditing = null; }
    }

    private bool DrawReminderSettings()
    {
        var changed = false;
        if (!Foldout("Reminder settings")) return false;
        var find = config.FindPlans;
        if (ImGui.Checkbox("Look for plans in my chats", ref find)) { config.FindPlans = find; changed = true; }
        Theme.Hint("Finds a day and time in recent messages, like \"raid tomorrow at 8\", and offers a reminder here. On your PC, without the AI. Nothing is set until you press Remind me.");
        var early = config.ReminderMinutes;
        if (ImGui.SliderInt("Minutes before", ref early, 0, 60)) { config.ReminderMinutes = Math.Clamp(early, 0, 60); changed = true; }
        var chat = config.ReminderInChat;
        if (ImGui.Checkbox("Also show it in the game chat (only you see it)", ref chat)) { config.ReminderInChat = chat; changed = true; }
        var sound = config.ReminderSound;
        if (ImGui.Checkbox("Play a sound", ref sound)) { config.ReminderSound = sound; changed = true; }
        return changed;
    }
}
