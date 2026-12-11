using System.Text.Json;
using System.Text.Json.Serialization;

namespace Barbershop.Services;

/// <summary>Loads and saves every record as JSON files in the data directory.</summary>
public class DataManager
{
    public static readonly string[] DataFiles =
    {
        "users.json", "branches.json", "employees.json", "customers.json", "services.json",
        "branch_services.json", "queue.json", "transactions.json", "payments.json",
        "attendance.json", "activity_logs.json", "settings.json"
    };

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    // The JSON last read from or written to each file, so Save() only rewrites files that actually changed.
    private readonly Dictionary<string, string> _lastSaved = new();

    public string DataDirectory { get; }
    public string BackupDirectory { get; }

    public List<User> Users { get; private set; } = new();
    public List<Branch> Branches { get; private set; } = new();
    public List<Employee> Employees { get; private set; } = new();
    public List<Customer> Customers { get; private set; } = new();
    public List<Service> Services { get; private set; } = new();
    public List<BranchService> BranchServices { get; private set; } = new();
    public List<QueueEntry> Queue { get; private set; } = new();
    public List<Transaction> Transactions { get; private set; } = new();
    public List<Payment> Payments { get; private set; } = new();
    public List<Attendance> Attendance { get; private set; } = new();
    public List<ActivityLog> ActivityLogs { get; private set; } = new();
    public AppSettings Settings { get; private set; } = new();

    /// <summary>Problems found while loading (for example a corrupted file), shown to the user at startup.</summary>
    public List<string> Warnings { get; } = new();

    public DataManager(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
        BackupDirectory = Path.Combine(Directory.GetParent(DataDirectory)?.FullName ?? DataDirectory, "Backups");
    }

    public void Load()
    {
        Directory.CreateDirectory(DataDirectory);
        Warnings.Clear();
        _lastSaved.Clear();

        Users = ReadList<User>("users.json");
        Branches = ReadList<Branch>("branches.json");
        Employees = ReadList<Employee>("employees.json");
        Customers = ReadList<Customer>("customers.json");
        Services = ReadList<Service>("services.json");
        BranchServices = ReadList<BranchService>("branch_services.json");
        Queue = ReadList<QueueEntry>("queue.json");
        Transactions = ReadList<Transaction>("transactions.json");
        Payments = ReadList<Payment>("payments.json");
        Attendance = ReadList<Attendance>("attendance.json");
        ActivityLogs = ReadList<ActivityLog>("activity_logs.json");
        Settings = Read<AppSettings>("settings.json") ?? new AppSettings();

        Save();
    }

    public void Save()
    {
        Directory.CreateDirectory(DataDirectory);
        Write("users.json", Users);
        Write("branches.json", Branches);
        Write("employees.json", Employees);
        Write("customers.json", Customers);
        Write("services.json", Services);
        Write("branch_services.json", BranchServices);
        Write("queue.json", Queue);
        Write("transactions.json", Transactions);
        Write("payments.json", Payments);
        Write("attendance.json", Attendance);
        Write("activity_logs.json", ActivityLogs);
        Write("settings.json", Settings);
    }

    public string PathOf(string fileName) => Path.Combine(DataDirectory, fileName);

    /// <summary>Returns the next sequential ID, e.g. NextId(ids, "TXN-", 5) gives "TXN-00042".</summary>
    public static string NextId(IEnumerable<string> existingIds, string prefix, int width)
    {
        int max = 0;
        foreach (var id in existingIds)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(id.AsSpan(prefix.Length), out int number) && number > max)
                max = number;
        }
        return prefix + (max + 1).ToString().PadLeft(width, '0');
    }

    /// <summary>Checks that a JSON file can be read, without loading it. Used before restoring a backup.</summary>
    public static bool IsReadable<T>(string path, out string error)
    {
        error = "";
        try
        {
            var text = File.ReadAllText(path);
            if (!string.IsNullOrWhiteSpace(text)) JsonSerializer.Deserialize<T>(text, JsonOptions);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            error = ex.Message;
            return false;
        }
    }

    private List<T> ReadList<T>(string fileName) => Read<List<T>>(fileName) ?? new List<T>();

    private T? Read<T>(string fileName) where T : class
    {
        var path = PathOf(fileName);
        if (!File.Exists(path)) return null;

        try
        {
            var text = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(text)) return null;
            var value = JsonSerializer.Deserialize<T>(text, JsonOptions);
            _lastSaved[fileName] = text;
            return value;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Keep the damaged file instead of overwriting it, so nothing is lost.
            var quarantine = $"{path}.corrupt-{DateTime.Now:yyyyMMddHHmmss}";
            File.Move(path, quarantine);
            Warnings.Add($"{fileName} could not be read and was set aside as {Path.GetFileName(quarantine)}. That data starts empty.");
            return null;
        }
    }

    private void Write<T>(string fileName, T value)
    {
        // Write to a temporary file first, then swap it in, so a crash never leaves a half-written file.
        var path = PathOf(fileName);
        var json = JsonSerializer.Serialize(value, JsonOptions);
        if (_lastSaved.TryGetValue(fileName, out var previous) && previous == json && File.Exists(path)) return;

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, json);
        if (File.Exists(path))
            File.Replace(tempPath, path, null);
        else
            File.Move(tempPath, path);
        _lastSaved[fileName] = json;
    }
}
