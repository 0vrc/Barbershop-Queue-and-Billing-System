using System.Text.Json.Serialization;

namespace Barbershop.Models;

/// <summary>A login account. Employees and customers each have a separate profile linked by UserId.</summary>
public class User
{
    public string Id { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public AccountStatus Status { get; set; } = AccountStatus.Active;
    public DateTime DateCreated { get; set; } = DateTime.Now;
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockoutUntil { get; set; }
    public DateTime? LastLogin { get; set; }

    [JsonIgnore]
    public bool IsActive => Status == AccountStatus.Active;

    public bool IsLockedOut(DateTime now) => LockoutUntil.HasValue && LockoutUntil.Value > now;
}
