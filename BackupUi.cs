using System.Text.Json;
using Dalamud.Bindings.ImGui;

namespace GrammarChat;

/// <summary>The Backup page: keeps your settings, notes and reminders in one file, and puts them back. The files stay on your PC.</summary>
public sealed partial class Plugin
{
    private const string BackupPage = "Backup";
    private List<FileInfo> backups = [];
    private long backupsReadAt;
    private string backupNote = "";
    /// <summary>What the next click confirms: "restore|name" or "delete|name".</summary>
    private string backupArmed = "";

    private string BackupFolder => Path.Combine(PluginInterface.GetPluginConfigDirectory(), "backups");

    private string? WriteBackup(string title)
    {
        try
        {
            // What was typed in the last moment belongs in it too.
            FlushNote(true);
            SaveCardNote();
            string json;
            lock (friendGate) json = Backup.Make(config, friends, Reminders.All, MistakeLog.Copy(), DateTime.Now);
            var path = Path.Combine(BackupFolder, $"{title} {ChatHistory.Stamp(DateTime.Now).Replace(':', '-')}.json");
            JsonFile.Save(path, json);
            backupsReadAt = 0;
            return Path.GetFileName(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not write a backup");
            return null;
        }
    }

    private void RestoreBackup(FileInfo file)
    {
        try
        {
            if (Backup.Read(File.ReadAllText(file.FullName)) is not { } contents) { backupNote = "That file is damaged, or isn't a Grammar Chat backup. Nothing was changed."; return; }
            if (WriteBackup("Before restoring") is not { } safety) { backupNote = "Couldn't keep a copy of your settings first, so nothing was changed."; return; }

            JsonFile.Save(RemindersFile, JsonSerializer.Serialize(contents.Reminders));
            JsonFile.Save(MistakesFile, JsonSerializer.Serialize(contents.Mistakes));
            // Read again from the new files when next needed.
            reminderStore = null;
            remindersShown.Clear();
            reminderOpen = false;
            reminderEditing = null;
            mistakeStore = null;
            mistakeVersion = -1;
            lock (friendGate) { friends = contents.Friends; friendForgets++; }
            SaveFriends();

            Backup.Apply(contents.Settings, config);
            config.Migrate();
            Presets.Ensure(config);
            ReplyStyles.Ensure(config);
            Theme.Configure(config.Look);
            PluginInterface.SavePluginConfig(config);

            noteDraft = NoteFor(noteFor);
            shownKey = 0;
            quietReadAt = 0;
            todayDirty = true;
            connectionTest = "";
            backupNote = $"Restored. What you had is in \"{safety}\".";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not restore a backup");
            backupNote = $"Couldn't restore everything: {e.Message}";
        }
    }

    private bool DrawBackupPage()
    {
        Theme.Hint("One file with your settings, styles, shortcuts, notes, reminders, mistakes and Friend memory. Useful before a big change, or to move to another PC.");
        Theme.Hint("Your API keys are left out, so type them again on another PC. Chat logs are not in it either. It does hold your notes about friends, so think before you share it.");
        if (Theme.PrimaryButton("Make a backup"))
        {
            backupArmed = "";
            backupNote = WriteBackup("Grammar Chat") is { } name ? $"Saved \"{name}\"." : "Couldn't save the backup.";
        }

        ImGui.SameLine();
        if (Theme.Quiet("Open the folder##backup")) OpenFolder(BackupFolder);
        if (backupNote.Length > 0) Theme.Hint(backupNote);

        Heading("Restore a backup");
        Theme.Hint("Replaces what you have now, except your API keys. A copy of what you have is made first. To use a file from another PC, put it in the folder.");
        if (backupsReadAt == 0 || Environment.TickCount64 - backupsReadAt > 2000)
        {
            backupsReadAt = Environment.TickCount64;
            try
            {
                var folder = new DirectoryInfo(BackupFolder);
                backups = folder.Exists ? folder.GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(50).ToList() : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { backups = []; }
        }

        if (backups.Count == 0) Theme.Hint("No backups yet.");
        foreach (var file in backups.ToList())
        {
            ImGui.TextWrapped(Path.GetFileNameWithoutExtension(file.Name));
            if (Confirmed("restore", file.Name, "Restore", "Click again to restore")) RestoreBackup(file);
            ImGui.SameLine();
            if (Confirmed("delete", file.Name, "Delete", "Click again to delete"))
            {
                try { file.Delete(); backupNote = $"Deleted \"{file.Name}\"."; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { backupNote = $"Couldn't delete it: {e.Message}"; }
                backupsReadAt = 0;
            }

            ImGui.Spacing();
        }

        return false; // Restoring saves by itself.
    }

    /// <summary>A button that needs a second click.</summary>
    private bool Confirmed(string what, string name, string label, string again)
    {
        var id = $"{what}|{name}";
        var armed = backupArmed == id;
        if (!Theme.Quiet($"{(armed ? again : label)}##{id}", armed)) return false;
        backupArmed = armed ? "" : id;
        return armed;
    }
}
