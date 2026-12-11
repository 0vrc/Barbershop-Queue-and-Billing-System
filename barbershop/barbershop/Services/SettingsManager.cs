namespace Barbershop.Services;

public record BackupInfo(string Name, string Path, DateTime Created, int FileCount);

public class SettingsManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;

    public SettingsManager(DataManager data, ActivityLogger log)
    {
        _data = data;
        _log = log;
    }

    public AppSettings Current => _data.Settings;

    /// <summary>Changes global settings. Only the business owner may do this.</summary>
    public void Update(Session session, string description, Action<AppSettings> change)
    {
        AccessControl.Require(session, Permission.ManageGlobalSettings);
        change(_data.Settings);
        _log.Log(session.User, "Settings Changed", description);
        _data.Save();
    }

    public string Backup(Session session, Action<string>? onFileCopied = null)
    {
        AccessControl.Require(session, Permission.BackupRestore);
        var path = CreateBackup("backup", onFileCopied);
        _log.Log(session.User, "Backup", $"Data backed up to {Path.GetFileName(path)}.");
        _data.Save();
        return path;
    }

    public IReadOnlyList<BackupInfo> ListBackups()
    {
        if (!Directory.Exists(_data.BackupDirectory)) return Array.Empty<BackupInfo>();
        return Directory.GetDirectories(_data.BackupDirectory)
            .Select(d => new DirectoryInfo(d))
            .Select(d => new BackupInfo(d.Name, d.FullName, d.CreationTime, d.GetFiles("*.json").Length))
            .OrderByDescending(b => b.Created)
            .ToList();
    }

    /// <summary>
    /// Restores a backup. The backup is checked first, and the current data is backed up automatically
    /// before anything is overwritten, so a restore can always be undone.
    /// </summary>
    public string Restore(Session session, BackupInfo backup, Action<string>? onFileCopied = null)
    {
        AccessControl.Require(session, Permission.BackupRestore);
        var problems = ValidateBackup(backup.Path);
        if (problems.Count > 0) throw new BusinessRuleException("The backup is not usable: " + string.Join(" ", problems));

        var safetyCopy = CreateBackup("pre-restore", null);
        foreach (var file in DataManager.DataFiles)
        {
            var source = Path.Combine(backup.Path, file);
            if (File.Exists(source)) File.Copy(source, _data.PathOf(file), overwrite: true);
            onFileCopied?.Invoke(file);
        }

        _data.Load();
        _log.Log(session.User, "Restore", $"Data restored from {backup.Name}. Previous data saved as {Path.GetFileName(safetyCopy)}.");
        _data.Save();
        return safetyCopy;
    }

    public IReadOnlyList<ActivityLog> GetLogs(Session session)
    {
        AccessControl.Require(session, Permission.ViewActivityLogs);
        return _data.ActivityLogs.OrderByDescending(l => l.Timestamp).ToList();
    }

    private static List<string> ValidateBackup(string folder)
    {
        var problems = new List<string>();
        var usersFile = Path.Combine(folder, "users.json");
        if (!File.Exists(usersFile)) problems.Add("users.json is missing.");
        else if (!DataManager.IsReadable<List<User>>(usersFile, out _)) problems.Add("users.json is damaged.");
        else
        {
            var users = System.Text.Json.JsonSerializer.Deserialize<List<User>>(File.ReadAllText(usersFile), DataManager.JsonOptions) ?? new();
            if (!users.Any(u => u.Role == UserRole.BusinessOwner)) problems.Add("It contains no Business Owner account.");
        }

        Check<List<Branch>>("branches.json");
        Check<List<Employee>>("employees.json");
        Check<List<Customer>>("customers.json");
        Check<List<Service>>("services.json");
        Check<List<BranchService>>("branch_services.json");
        Check<List<QueueEntry>>("queue.json");
        Check<List<Transaction>>("transactions.json");
        Check<List<Payment>>("payments.json");
        Check<List<Attendance>>("attendance.json");
        Check<List<ActivityLog>>("activity_logs.json");
        Check<AppSettings>("settings.json");
        return problems;

        void Check<T>(string file)
        {
            var path = Path.Combine(folder, file);
            if (File.Exists(path) && !DataManager.IsReadable<T>(path, out var error)) problems.Add($"{file} is damaged ({error}).");
        }
    }

    private string CreateBackup(string prefix, Action<string>? onFileCopied)
    {
        _data.Save();
        var folder = Path.Combine(_data.BackupDirectory, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
        Directory.CreateDirectory(folder);
        foreach (var file in DataManager.DataFiles)
        {
            var source = _data.PathOf(file);
            if (File.Exists(source)) File.Copy(source, Path.Combine(folder, file));
            onFileCopied?.Invoke(file);
        }
        return folder;
    }
}
