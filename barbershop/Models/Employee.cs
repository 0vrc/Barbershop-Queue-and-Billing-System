using System.Text.Json.Serialization;

namespace Barbershop.Models;

public class WorkShift
{
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }

    public override string ToString() => $"{Start:h:mm tt} - {End:h:mm tt}";
}

/// <summary>
/// Base class for every branch employee. The concrete subclass decides the position, role and duties,
/// and is stored in employees.json with a "type" discriminator.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(BranchManager), "BranchManager")]
[JsonDerivedType(typeof(Receptionist), "Receptionist")]
[JsonDerivedType(typeof(Cashier), "Cashier")]
[JsonDerivedType(typeof(Barber), "Barber")]
public abstract class Employee
{
    public string Id { get; set; } = "";
    public string UserId { get; set; } = "";
    public string? BranchId { get; set; }
    public DateTime HireDate { get; set; } = DateTime.Now;
    public List<WorkShift> Schedule { get; set; } = DefaultSchedule();

    [JsonIgnore] public abstract EmployeePosition Position { get; }
    [JsonIgnore] public abstract UserRole Role { get; }
    [JsonIgnore] public abstract string Duties { get; }

    public static Employee Create(EmployeePosition position) => position switch
    {
        EmployeePosition.BranchManager => new BranchManager(),
        EmployeePosition.Receptionist => new Receptionist(),
        EmployeePosition.Cashier => new Cashier(),
        EmployeePosition.Barber => new Barber(),
        _ => throw new ArgumentOutOfRangeException(nameof(position))
    };

    /// <summary>Creates a copy of this employee with a different position, keeping ID, branch and schedule.</summary>
    public Employee ConvertTo(EmployeePosition position)
    {
        var converted = Create(position);
        converted.Id = Id;
        converted.UserId = UserId;
        converted.BranchId = BranchId;
        converted.HireDate = HireDate;
        converted.Schedule = Schedule;
        return converted;
    }

    public static List<WorkShift> DefaultSchedule()
    {
        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday };
        return days.Select(d => new WorkShift { Day = d, Start = new TimeOnly(9, 0), End = new TimeOnly(18, 0) }).ToList();
    }
}

public class BranchManager : Employee
{
    public override EmployeePosition Position => EmployeePosition.BranchManager;
    public override UserRole Role => UserRole.BranchManager;
    public override string Duties => "Runs the branch: staff, schedules, queue, services, billing and branch reports.";
}

public class Receptionist : Employee
{
    public override EmployeePosition Position => EmployeePosition.Receptionist;
    public override UserRole Role => UserRole.Receptionist;
    public override string Duties => "Registers customers, manages the queue and assigns barbers.";
}

public class Cashier : Employee
{
    public override EmployeePosition Position => EmployeePosition.Cashier;
    public override UserRole Role => UserRole.Cashier;
    public override string Duties => "Bills completed services, accepts payments and issues receipts.";
}

public class Barber : Employee
{
    public BarberAvailability Availability { get; set; } = BarberAvailability.OffDuty;
    public string Specialty { get; set; } = "General Grooming";

    public override EmployeePosition Position => EmployeePosition.Barber;
    public override UserRole Role => UserRole.Barber;
    public override string Duties => "Accepts assigned customers and performs the requested services.";
}
