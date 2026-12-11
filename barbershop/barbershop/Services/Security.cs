using System.Security.Cryptography;

namespace Barbershop.Services;

/// <summary>Thrown when an operation breaks a business rule (e.g. billing a queue entry twice).</summary>
public class BusinessRuleException : Exception
{
    public BusinessRuleException(string message) : base(message) { }
}

/// <summary>PBKDF2 (SHA-256) password hashing with a random salt per password.</summary>
public static class PasswordHasher
{
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const string Scheme = "PBKDF2-SHA256";

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{Scheme}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string storedHash)
    {
        var parts = storedHash.Split('$');
        if (parts.Length != 4 || parts[0] != Scheme || !int.TryParse(parts[1], out int iterations)) return false;

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>The logged-in user plus their employee or customer profile.</summary>
public class Session
{
    public User User { get; }
    public Employee? Employee { get; }
    public Customer? Customer { get; }
    public DateTime LoginTime { get; } = DateTime.Now;

    public Session(User user, Employee? employee, Customer? customer)
    {
        User = user;
        Employee = employee;
        Customer = customer;
    }

    public UserRole Role => User.Role;
    public string? BranchId => Employee?.BranchId;
    public bool IsOwner => Role == UserRole.BusinessOwner;
}

public enum Permission
{
    ManageBranches,
    ViewAllBranches,
    ManageBranchSettings,
    ManageManagers,
    ManageStaff,
    ViewBranchStaff,
    ManageServiceCatalog,
    ManageBranchServices,
    ManageQueue,
    JoinQueue,
    RegisterCustomers,
    ViewCustomers,
    EditCustomers,
    ServeCustomers,
    CreateBills,
    ProcessPayments,
    VoidTransactions,
    ApproveRefunds,
    ViewTransactions,
    ViewAllReports,
    ViewBranchReports,
    ViewOwnPerformance,
    ManageGlobalSettings,
    ViewActivityLogs,
    BackupRestore,
    TrackAttendance
}

/// <summary>
/// Role-based permissions. Every manager class calls these checks inside the method that does the work,
/// so hiding a menu option is never the only protection.
/// </summary>
public static class AccessControl
{
    private static readonly Dictionary<UserRole, HashSet<Permission>> RolePermissions = new()
    {
        [UserRole.BusinessOwner] = new HashSet<Permission>(Enum.GetValues<Permission>().Where(p => p is not (Permission.ServeCustomers or Permission.JoinQueue or Permission.TrackAttendance or Permission.ViewOwnPerformance))),
        [UserRole.BranchManager] = new HashSet<Permission>
        {
            Permission.ManageBranchSettings, Permission.ManageStaff, Permission.ViewBranchStaff, Permission.ManageBranchServices,
            Permission.ManageQueue, Permission.RegisterCustomers, Permission.ViewCustomers, Permission.EditCustomers,
            Permission.CreateBills, Permission.ProcessPayments, Permission.VoidTransactions, Permission.ApproveRefunds,
            Permission.ViewTransactions, Permission.ViewBranchReports, Permission.TrackAttendance
        },
        [UserRole.Receptionist] = new HashSet<Permission>
        {
            Permission.ViewBranchStaff, Permission.ManageQueue, Permission.RegisterCustomers, Permission.ViewCustomers, Permission.TrackAttendance
        },
        [UserRole.Cashier] = new HashSet<Permission>
        {
            Permission.ViewBranchStaff, Permission.ViewCustomers, Permission.CreateBills, Permission.ProcessPayments,
            Permission.VoidTransactions, Permission.ViewTransactions, Permission.TrackAttendance
        },
        [UserRole.Barber] = new HashSet<Permission>
        {
            Permission.ServeCustomers, Permission.ViewOwnPerformance, Permission.TrackAttendance
        },
        [UserRole.Customer] = new HashSet<Permission>
        {
            Permission.JoinQueue
        }
    };

    public static bool Has(Session session, Permission permission) =>
        session.User.IsActive && RolePermissions[session.Role].Contains(permission);

    public static void Require(Session session, Permission permission)
    {
        if (!Has(session, permission))
            throw new UnauthorizedAccessException($"Your role ({session.Role.Label()}) is not allowed to perform this action.");
    }

    /// <summary>Requires the permission and, for anyone but the owner, that the branch is their own.</summary>
    public static void RequireBranch(Session session, Permission permission, string? branchId)
    {
        Require(session, permission);
        if (session.IsOwner) return;
        if (branchId == null || session.BranchId != branchId)
            throw new UnauthorizedAccessException("You can only access records of your own branch.");
    }
}
