namespace Barbershop.Models;

public enum UserRole { BusinessOwner, BranchManager, Receptionist, Cashier, Barber, Customer }

public enum AccountStatus { Active, Inactive }

public enum BranchStatus { Active, Inactive }

public enum BarberAvailability { Available, Busy, OnBreak, OffDuty }

public enum QueueStatus { Waiting, Assigned, Accepted, InService, Completed, Paid, Skipped, Cancelled }

public enum PaymentMethod { Cash, GCash, Maya, Other }

public enum PaymentStatus { Pending, Paid, Voided, Refunded }

public enum EmployeePosition { BranchManager, Receptionist, Cashier, Barber }

public enum DiscountType { None, SeniorCitizen, PWD, Percentage, FixedAmount }

public enum CommissionType { None, Percentage, FixedPerService }

public static class EnumLabels
{
    public static string Label(this UserRole role) => role switch
    {
        UserRole.BusinessOwner => "Business Owner",
        UserRole.BranchManager => "Branch Manager",
        _ => role.ToString()
    };

    public static string Label(this EmployeePosition position) =>
        position == EmployeePosition.BranchManager ? "Branch Manager" : position.ToString();

    public static string Label(this QueueStatus status) =>
        status == QueueStatus.InService ? "In Service" : status.ToString();

    public static string Label(this BarberAvailability availability) => availability switch
    {
        BarberAvailability.OnBreak => "On Break",
        BarberAvailability.OffDuty => "Off Duty",
        _ => availability.ToString()
    };

    public static string Label(this DiscountType type) => type switch
    {
        DiscountType.SeniorCitizen => "Senior Citizen",
        DiscountType.PWD => "PWD",
        DiscountType.FixedAmount => "Fixed Amount",
        _ => type.ToString()
    };

    public static string Label(this CommissionType type) => type switch
    {
        CommissionType.FixedPerService => "Fixed Amount per Service",
        _ => type.ToString()
    };

    public static string Label(this PaymentMethod method) => method.ToString();

    /// <summary>Waiting, Assigned, Accepted or In Service: the customer is still in line or in the chair.</summary>
    public static bool IsOpen(this QueueStatus status) =>
        status is QueueStatus.Waiting or QueueStatus.Assigned or QueueStatus.Accepted or QueueStatus.InService;

    /// <summary>Statuses where the customer has not yet sat down in the chair.</summary>
    public static bool IsWaitingForService(this QueueStatus status) =>
        status is QueueStatus.Waiting or QueueStatus.Assigned or QueueStatus.Accepted;
}
