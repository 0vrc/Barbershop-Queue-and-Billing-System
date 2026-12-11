namespace Barbershop.Services;

public record OfferedService(Service Service, decimal Price);

/// <summary>The service catalog (owner) and which services each branch offers (owner and branch managers).</summary>
public class BranchServiceManager
{
    public static readonly string[] CategoryOrder = { "Men's Haircuts", "Women's Haircuts", "Shaving & Grooming", "Hair Treatments" };

    private readonly DataManager _data;
    private readonly ActivityLogger _log;

    public BranchServiceManager(DataManager data, ActivityLogger log)
    {
        _data = data;
        _log = log;
    }

    public static int CategoryRank(string category)
    {
        int index = Array.IndexOf(CategoryOrder, category);
        return index < 0 ? CategoryOrder.Length : index;
    }

    public IReadOnlyList<Service> GetCatalog() =>
        _data.Services.OrderBy(s => CategoryRank(s.Category)).ThenBy(s => s.Category).ThenBy(s => s.Id).ToList();

    public IReadOnlyList<string> GetCategories() =>
        _data.Services.Select(s => s.Category).Distinct().OrderBy(CategoryRank).ThenBy(c => c).ToList();

    public Service? Find(string? serviceId) => _data.Services.FirstOrDefault(s => s.Id == serviceId);

    public Service Add(Session session, string category, string name, decimal price, int durationMinutes)
    {
        AccessControl.Require(session, Permission.ManageServiceCatalog);
        ValidateService(category, name, price, durationMinutes, null);

        var service = new Service
        {
            Id = DataManager.NextId(_data.Services.Select(s => s.Id), "SVC-", 3),
            Category = category.Trim(),
            Name = name.Trim(),
            Price = price,
            DurationMinutes = durationMinutes,
            IsActive = true,
            DateCreated = DateTime.Now
        };
        _data.Services.Add(service);
        EnsureBranchRecords();
        _log.Log(session.User, "Service Added", $"{service.Id} {service.Name} ({service.Category}) added at {price:N2}.");
        _data.Save();
        return service;
    }

    public void Edit(Session session, Service service, string category, string name, int durationMinutes)
    {
        AccessControl.Require(session, Permission.ManageServiceCatalog);
        ValidateService(category, name, service.Price, durationMinutes, service.Id);
        service.Category = category.Trim();
        service.Name = name.Trim();
        service.DurationMinutes = durationMinutes;
        _log.Log(session.User, "Service Edited", $"{service.Id} updated to {service.Name} ({service.Category}), {durationMinutes} min.");
        _data.Save();
    }

    public void ChangePrice(Session session, Service service, decimal newPrice)
    {
        AccessControl.Require(session, Permission.ManageServiceCatalog);
        ValidatePrice(newPrice);
        var oldPrice = service.Price;
        service.Price = newPrice;
        // Completed transactions keep their own copy of the price, so history is unaffected.
        _log.Log(session.User, "Service Price Changed", $"{service.Id} {service.Name}: {oldPrice:N2} -> {newPrice:N2}.");
        _data.Save();
    }

    public void SetActive(Session session, Service service, bool active)
    {
        AccessControl.Require(session, Permission.ManageServiceCatalog);
        service.IsActive = active;
        _log.Log(session.User, active ? "Service Activated" : "Service Deactivated", $"{service.Id} {service.Name}.");
        _data.Save();
    }

    /// <summary>Makes sure every branch has an availability record for every service (new ones default to available).</summary>
    public void EnsureBranchRecords()
    {
        foreach (var branch in _data.Branches)
            foreach (var service in _data.Services)
                if (!_data.BranchServices.Any(bs => bs.BranchId == branch.Id && bs.ServiceId == service.Id))
                    _data.BranchServices.Add(new BranchService { BranchId = branch.Id, ServiceId = service.Id, IsAvailable = true });
    }

    public BranchService? GetBranchService(string branchId, string serviceId) =>
        _data.BranchServices.FirstOrDefault(bs => bs.BranchId == branchId && bs.ServiceId == serviceId);

    public decimal PriceAt(string branchId, Service service) =>
        GetBranchService(branchId, service.Id)?.PriceOverride ?? service.Price;

    /// <summary>Services that are active in the catalog and available at the branch, with the branch price.</summary>
    public IReadOnlyList<OfferedService> GetOffered(string branchId) =>
        GetCatalog()
            .Where(s => s.IsActive && (GetBranchService(branchId, s.Id)?.IsAvailable ?? false))
            .Select(s => new OfferedService(s, PriceAt(branchId, s)))
            .ToList();

    public void SetBranchAvailability(Session session, string branchId, IReadOnlyCollection<string> availableServiceIds)
    {
        AccessControl.RequireBranch(session, Permission.ManageBranchServices, branchId);
        EnsureBranchRecords();
        foreach (var record in _data.BranchServices.Where(bs => bs.BranchId == branchId))
            record.IsAvailable = availableServiceIds.Contains(record.ServiceId);
        _log.Log(session.User, "Branch Services Updated", $"{availableServiceIds.Count} service(s) now offered at {branchId}.", branchId);
        _data.Save();
    }

    public void SetBranchPrice(Session session, string branchId, Service service, decimal? price)
    {
        AccessControl.RequireBranch(session, Permission.ManageBranchServices, branchId);
        if (!session.IsOwner && !_data.Settings.AllowManagerPriceOverride)
            throw new UnauthorizedAccessException("The owner has not allowed branch managers to set branch prices.");
        if (price.HasValue) ValidatePrice(price.Value);

        EnsureBranchRecords();
        var record = GetBranchService(branchId, service.Id)!;
        var old = record.PriceOverride ?? service.Price;
        record.PriceOverride = price;
        _log.Log(session.User, "Service Price Changed",
            $"Branch price of {service.Id} {service.Name} at {branchId}: {old:N2} -> {(price ?? service.Price):N2}{(price == null ? " (catalog price)" : "")}.", branchId);
        _data.Save();
    }

    private void ValidateService(string category, string name, decimal price, int duration, string? existingId)
    {
        Validation.Ensure(Validation.CheckText(category, 40, "Category"));
        Validation.Ensure(Validation.CheckText(name, 50, "Service name"));
        ValidatePrice(price);
        if (duration is < 5 or > 480) throw new BusinessRuleException("Duration must be between 5 and 480 minutes.");
        if (_data.Services.Any(s => s.Id != existingId &&
                                    s.Category.Equals(category.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                    s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new BusinessRuleException($"'{name.Trim()}' already exists in {category.Trim()}.");
    }

    private static void ValidatePrice(decimal price)
    {
        if (price <= 0) throw new BusinessRuleException("Price must be greater than zero.");
        if (price > 100_000) throw new BusinessRuleException("Price must not exceed 100,000.");
        if (decimal.Round(price, 2) != price) throw new BusinessRuleException("Price can have at most two decimal places.");
    }
}
