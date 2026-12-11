namespace Barbershop.Services;

public class ActivityLogger
{
    private readonly DataManager _data;

    public ActivityLogger(DataManager data) => _data = data;

    /// <summary>Adds a log entry. The caller saves the data afterwards together with its own changes.</summary>
    public void Log(User? user, string action, string description, string? branchId = null)
    {
        _data.ActivityLogs.Add(new ActivityLog
        {
            Id = DataManager.NextId(_data.ActivityLogs.Select(l => l.Id), "LOG-", 6),
            UserId = user?.Id ?? "-",
            Username = user?.Username ?? "-",
            Action = action,
            Description = description,
            Timestamp = DateTime.Now,
            BranchId = branchId
        });
    }
}

public class AuthenticationService
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;

    public AuthenticationService(DataManager data, ActivityLogger log)
    {
        _data = data;
        _log = log;
    }

    private AppSettings Settings => _data.Settings;

    public bool OwnerExists => _data.Users.Any(u => u.Role == UserRole.BusinessOwner);

    public User? FindByUsername(string username) =>
        _data.Users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));

    public User? FindUser(string? userId) => _data.Users.FirstOrDefault(u => u.Id == userId);

    public bool IsUsernameTaken(string username, string? exceptUserId = null) =>
        _data.Users.Any(u => u.Id != exceptUserId && u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));

    public string? CheckNewPassword(string password) => Validation.CheckPassword(password, Settings.MinPasswordLength);

    public User CreateInitialOwner(string fullName, string username, string password)
    {
        if (OwnerExists) throw new BusinessRuleException("A Business Owner account already exists.");
        var owner = BuildUser(fullName, username, password, UserRole.BusinessOwner);
        _data.Users.Add(owner);
        _log.Log(owner, "Owner Setup", $"Initial Business Owner account '{owner.Username}' created.");
        _data.Save();
        return owner;
    }

    /// <summary>Validates and creates (but does not store) a new user account with a hashed password.</summary>
    internal User BuildUser(string fullName, string username, string password, UserRole role)
    {
        Validation.Ensure(Validation.CheckName(fullName));
        Validation.Ensure(Validation.CheckUsername(username));
        if (IsUsernameTaken(username)) throw new BusinessRuleException($"Username '{username}' is already taken.");
        Validation.Ensure(CheckNewPassword(password));

        return new User
        {
            Id = DataManager.NextId(_data.Users.Select(u => u.Id), "USR-", 4),
            FullName = fullName.Trim(),
            Username = username.Trim(),
            PasswordHash = PasswordHasher.Hash(password),
            Role = role,
            Status = AccountStatus.Active,
            DateCreated = DateTime.Now
        };
    }

    public Session Login(string username, string password)
    {
        var now = DateTime.Now;
        var user = FindByUsername(username);
        if (user == null)
        {
            _log.Log(null, "Failed Login", $"Login attempt with unknown username '{username.Trim()}'.");
            _data.Save();
            throw new BusinessRuleException("Invalid username or password.");
        }

        if (user.IsLockedOut(now))
            throw new BusinessRuleException($"This account is temporarily locked after too many failed attempts. Try again after {user.LockoutUntil:h:mm tt}.");

        if (!PasswordHasher.Verify(password, user.PasswordHash))
        {
            user.FailedLoginAttempts++;
            string detail = $"Wrong password for '{user.Username}' (attempt {user.FailedLoginAttempts}).";
            if (user.FailedLoginAttempts >= Settings.MaxFailedLogins)
            {
                user.LockoutUntil = now.AddMinutes(Settings.LockoutMinutes);
                user.FailedLoginAttempts = 0;
                detail += $" Account locked for {Settings.LockoutMinutes} minute(s).";
            }
            _log.Log(user, "Failed Login", detail);
            _data.Save();
            throw new BusinessRuleException("Invalid username or password.");
        }

        var session = BuildSession(user);
        bool profileInactive = session.Customer is { IsActive: false };
        if (!user.IsActive || profileInactive)
        {
            _log.Log(user, "Failed Login", $"Inactive account '{user.Username}' tried to log in.");
            _data.Save();
            throw new BusinessRuleException("This account is inactive. Please contact the branch management.");
        }

        user.FailedLoginAttempts = 0;
        user.LockoutUntil = null;
        user.LastLogin = now;
        _log.Log(user, "Login", $"{user.Role.Label()} '{user.Username}' logged in.", session.BranchId);
        _data.Save();
        return session;
    }

    public Session BuildSession(User user) => new(
        user,
        _data.Employees.FirstOrDefault(e => e.UserId == user.Id),
        _data.Customers.FirstOrDefault(c => c.UserId == user.Id));

    public void Logout(Session session)
    {
        _log.Log(session.User, "Logout", $"'{session.User.Username}' logged out.", session.BranchId);
        _data.Save();
    }

    /// <summary>Public self-registration. Only ever creates Customer accounts.</summary>
    public Customer RegisterCustomer(string fullName, string username, string password)
    {
        var user = BuildUser(fullName, username, password, UserRole.Customer);
        _data.Users.Add(user);

        var customer = new Customer
        {
            Id = DataManager.NextId(_data.Customers.Select(c => c.Id), "CUS-", 5),
            UserId = user.Id,
            FullName = user.FullName,
            DateRegistered = DateTime.Now
        };
        _data.Customers.Add(customer);

        _log.Log(user, "Customer Registration", $"Customer account '{user.Username}' registered ({customer.Id}).");
        _data.Save();
        return customer;
    }

    public void ChangePassword(Session session, string currentPassword, string newPassword)
    {
        if (!PasswordHasher.Verify(currentPassword, session.User.PasswordHash))
            throw new BusinessRuleException("Current password is incorrect.");
        Validation.Ensure(CheckNewPassword(newPassword));
        if (currentPassword == newPassword) throw new BusinessRuleException("The new password must be different from the current one.");

        session.User.PasswordHash = PasswordHasher.Hash(newPassword);
        _log.Log(session.User, "Password Changed", $"'{session.User.Username}' changed their password.", session.BranchId);
        _data.Save();
    }

    public void ChangeUsername(Session session, string newUsername, string currentPassword)
    {
        if (!PasswordHasher.Verify(currentPassword, session.User.PasswordHash))
            throw new BusinessRuleException("Current password is incorrect.");
        Validation.Ensure(Validation.CheckUsername(newUsername));
        if (IsUsernameTaken(newUsername, session.User.Id)) throw new BusinessRuleException($"Username '{newUsername}' is already taken.");

        var old = session.User.Username;
        session.User.Username = newUsername.Trim();
        _log.Log(session.User, "Username Changed", $"Username changed from '{old}' to '{session.User.Username}'.", session.BranchId);
        _data.Save();
    }

    public void UpdateProfile(Session session, string fullName)
    {
        Validation.Ensure(Validation.CheckName(fullName));

        session.User.FullName = fullName.Trim();
        if (session.Customer != null) session.Customer.FullName = session.User.FullName;
        _log.Log(session.User, "Profile Updated", $"'{session.User.Username}' updated their profile.", session.BranchId);
        _data.Save();
    }

    internal void SetPassword(User user, string newPassword)
    {
        Validation.Ensure(CheckNewPassword(newPassword));
        user.PasswordHash = PasswordHasher.Hash(newPassword);
        user.FailedLoginAttempts = 0;
        user.LockoutUntil = null;
    }

    /// <summary>
    /// Verifies a supervisor's credentials for an approval (refunds, large discounts).
    /// Only the owner or an active manager of the given branch may approve.
    /// </summary>
    public User VerifyApprover(string username, string password, string branchId)
    {
        var user = FindByUsername(username);
        if (user == null || !user.IsActive || !PasswordHasher.Verify(password, user.PasswordHash))
            throw new BusinessRuleException("Approval failed: invalid supervisor credentials.");

        if (user.Role == UserRole.BusinessOwner) return user;
        var employee = _data.Employees.FirstOrDefault(e => e.UserId == user.Id);
        if (user.Role == UserRole.BranchManager && employee?.BranchId == branchId) return user;

        throw new BusinessRuleException("Approval failed: only the owner or this branch's manager can approve.");
    }
}
