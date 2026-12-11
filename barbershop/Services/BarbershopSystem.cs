namespace Barbershop.Services;

/// <summary>Creates the data store and every manager, and wires them together.</summary>
public class BarbershopSystem
{
    public DataManager Data { get; }
    public ActivityLogger Logger { get; }
    public AuthenticationService Auth { get; }
    public BranchServiceManager Catalog { get; }
    public BranchRegistry Branches { get; }
    public EmployeeManager Employees { get; }
    public CustomerManager Customers { get; }
    public QueueManager Queue { get; }
    public BillingManager Billing { get; }
    public ReportManager Reports { get; }
    public AttendanceManager Attendance { get; }
    public SettingsManager Settings { get; }

    public BarbershopSystem(string dataDirectory)
    {
        Data = new DataManager(dataDirectory);
        Logger = new ActivityLogger(Data);
        Auth = new AuthenticationService(Data, Logger);
        Catalog = new BranchServiceManager(Data, Logger);
        Branches = new BranchRegistry(Data, Logger, Catalog);
        Employees = new EmployeeManager(Data, Logger, Auth);
        Customers = new CustomerManager(Data, Logger);
        Queue = new QueueManager(Data, Logger, Catalog, Employees);
        Billing = new BillingManager(Data, Logger, Catalog, Employees);
        Reports = new ReportManager(Data);
        Attendance = new AttendanceManager(Data, Logger, Employees);
        Settings = new SettingsManager(Data, Logger);
    }

    /// <summary>Loads all JSON files, creates the official service catalog if missing, and repairs branch-service links.</summary>
    public void Load()
    {
        Data.Load();
        SeedData.EnsureCatalog(Data);
        Catalog.EnsureBranchRecords();
        Data.Save();
    }
}
