namespace Barbershop.Services;

public record DemoAccount(string Role, string Branch, string FullName, string Username);

/// <summary>
/// The official service catalog (always created when services.json is empty) and optional demonstration data.
/// Demo data is only loaded on request and only when no branches exist, so real records are never overwritten.
/// </summary>
public static class SeedData
{
    public const string DemoPassword = "demo123";

    private static readonly string[] MensHaircuts =
    {
        "Classic / Regular Cut", "Crew Cut", "Buzz Cut", "French Crop", "Caesar Cut", "Textured Crop", "Two Block",
        "Undercut", "Slick Back", "Pompadour", "Quiff", "Side Part", "Taper Cut", "Low Fade", "Mid Fade", "High Fade",
        "Skin Fade", "Burst Fade", "Mullet", "Edgar Cut"
    };

    private static readonly string[] WomensHaircuts =
    {
        "Classic / Regular Cut", "Bob Cut", "Layered Cut", "Long Layer Cut", "Short Layer Cut", "Wolf Cut", "Butterfly Cut",
        "Shag Cut", "Pixie Cut", "Bixie Cut", "Hime Cut", "U-Cut", "V-Cut", "Straight Cut", "Korean Layer Cut",
        "Curtain Bangs", "Blunt Cut", "Lob (Long Bob)"
    };

    private static readonly string[] Grooming = { "Clean Shave", "Beard Shave", "Beard Trim", "Mustache Trim", "Eyebrow Trim" };

    public static void EnsureCatalog(DataManager data)
    {
        if (data.Services.Count > 0) return;

        int number = 0;
        void Add(string category, string name, decimal price, int minutes) => data.Services.Add(new Service
        {
            Id = $"SVC-{++number:000}",
            Category = category,
            Name = name,
            Price = price,
            DurationMinutes = minutes,
            IsActive = true,
            DateCreated = DateTime.Now
        });

        foreach (var name in MensHaircuts) Add("Men's Haircuts", name, 150m, 30);
        foreach (var name in WomensHaircuts) Add("Women's Haircuts", name, 300m, 45);
        foreach (var name in Grooming) Add("Shaving & Grooming", name, 70m, 15);
        Add("Hair Treatments", "Hair Color", 350m, 90);
        Add("Hair Treatments", "Hair Perm", 500m, 120);
        Add("Hair Treatments", "Hair Rebond", 800m, 180);
    }

    private record StaffSeed(EmployeePosition Position, string FullName, string Username, string Specialty = "");

    private record BranchSeed(string Name, string Location, DateTime Created, StaffSeed[] Staff);

    private static readonly BranchSeed[] DemoBranches =
    {
        new("CITU Barbershop", "Cebu City, Cebu", new DateTime(2024, 12, 10), new StaffSeed[]
        {
            new(EmployeePosition.BranchManager, "Julierns Sems", "citu.manager"),
            new(EmployeePosition.Receptionist, "Maria Reyes", "citu.reception"),
            new(EmployeePosition.Cashier, "Ana Lopez", "citu.cashier"),
            new(EmployeePosition.Barber, "Alex Ramos", "citu.alex", "Fades and Tapers"),
            new(EmployeePosition.Barber, "James Villanueva", "citu.james", "Hair Color"),
        }),
        new("Biglang Gwapo Barbershop", "Liloan, Cebu", new DateTime(2025, 12, 10), new StaffSeed[]
        {
            new(EmployeePosition.BranchManager, "Red Kurt Bazar", "bg.manager"),
            new(EmployeePosition.Receptionist, "Rosa Mendoza", "bg.reception"),
            new(EmployeePosition.Cashier, "Grace Tan", "bg.cashier"),
            new(EmployeePosition.Barber, "Carlo Bautista", "bg.carlo", "Classic Cuts"),
            new(EmployeePosition.Barber, "Miguel Torres", "bg.miguel", "Beard Grooming"),
        }),
        new("Ubec Cologne Barbershop", "Colon Street, Cebu City", new DateTime(2025, 12, 10), new StaffSeed[]
        {
            new(EmployeePosition.BranchManager, "John Kristoff Misa", "ubec.manager"),
            new(EmployeePosition.Receptionist, "Joy Fernandez", "ubec.reception"),
            new(EmployeePosition.Cashier, "Lea Navarro", "ubec.cashier"),
            new(EmployeePosition.Barber, "Paolo Dizon", "ubec.paolo", "Women's Cuts"),
            new(EmployeePosition.Barber, "Rico Castillo", "ubec.rico", "Hair Treatments"),
        }),
    };

    private static readonly string[] FirstNames =
    {
        "Mark", "John", "Peter", "Carl", "Angelo", "Bea", "Kristine", "Joshua", "Paul", "Nicole", "Jericho", "Camille",
        "Ramil", "Dianne", "Kevin", "Shiela", "Bryan", "Jasmine", "Noel", "Patricia", "Arnel", "Liezl", "Christian", "Mae"
    };

    private static readonly string[] LastNames =
    {
        "Santos", "Cruz", "Reyes", "Garcia", "Aquino", "Bautista", "Gonzales", "Flores", "Villareal", "Mercado",
        "Castro", "Ramirez", "Pascual", "Domingo", "Salazar", "Navarro", "Ocampo", "Valdez", "Tolentino", "Cabrera"
    };

    public static bool CanLoadDemo(DataManager data) => data.Branches.Count == 0;

    /// <summary>Creates the three sample branches, their staff, customers and 20 past sales per branch (today's queue starts empty).</summary>
    public static List<DemoAccount> LoadDemoData(DataManager data, BranchServiceManager catalog, User owner, Action<string, double>? progress = null)
    {
        if (!CanLoadDemo(data)) throw new BusinessRuleException("Demo data can only be loaded when no branches exist.");
        EnsureCatalog(data);

        var random = new Random(20241210);
        var accounts = new List<DemoAccount>();
        var today = DateTime.Today;
        int totalSteps = DemoBranches.Sum(b => b.Staff.Length) + 1 + DemoBranches.Length;
        int step = 0;
        void Report(string message) => progress?.Invoke(message, ++step * 100.0 / totalSteps);

        // Branches
        int branchNo = NextNumber(data.Branches.Select(b => b.Id), "BR-");
        var branches = new List<(Branch Branch, BranchSeed Seed)>();
        foreach (var seed in DemoBranches)
        {
            var branch = new Branch
            {
                Id = $"BR-{branchNo++:000}",
                Name = seed.Name,
                Location = seed.Location,
                Status = BranchStatus.Active,
                DateCreated = seed.Created
            };
            data.Branches.Add(branch);
            branches.Add((branch, seed));
        }
        catalog.EnsureBranchRecords();

        // Staff accounts (password hashing is the slow part, so progress is reported per account)
        int userNo = NextNumber(data.Users.Select(u => u.Id), "USR-");
        int employeeNo = NextNumber(data.Employees.Select(e => e.Id), "EMP-");
        var barbersByBranch = new Dictionary<string, List<Barber>>();
        foreach (var (branch, seed) in branches)
        {
            barbersByBranch[branch.Id] = new List<Barber>();
            foreach (var staff in seed.Staff)
            {
                if (data.Users.Any(u => u.Username.Equals(staff.Username, StringComparison.OrdinalIgnoreCase)))
                {
                    Report($"Skipped existing username {staff.Username}");
                    continue;
                }
                var user = new User
                {
                    Id = $"USR-{userNo++:0000}",
                    FullName = staff.FullName,
                    Username = staff.Username,
                    PasswordHash = PasswordHasher.Hash(DemoPassword),
                    Role = Employee.Create(staff.Position).Role,
                    DateCreated = seed.Created
                };
                var employee = Employee.Create(staff.Position);
                employee.Id = $"EMP-{employeeNo++:0000}";
                employee.UserId = user.Id;
                employee.BranchId = branch.Id;
                employee.HireDate = seed.Created;
                if (employee is Barber barber)
                {
                    barber.Specialty = staff.Specialty;
                    barber.Availability = BarberAvailability.Available;
                    barbersByBranch[branch.Id].Add(barber);
                }
                data.Users.Add(user);
                data.Employees.Add(employee);
                accounts.Add(new DemoAccount(staff.Position.Label(), branch.Name, staff.FullName, staff.Username));
                Report($"Created {staff.Position.Label()} {staff.FullName}");
            }
        }

        // Customers: 20 per branch, including one with a login account
        const int CustomersPerBranch = 20;
        int customerNo = NextNumber(data.Customers.Select(c => c.Id), "CUS-");
        var customers = new List<Customer>();
        var usedNames = new HashSet<string>(data.Customers.Select(c => c.FullName), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; customers.Count < CustomersPerBranch * branches.Count && i < 1000; i++)
        {
            var name = $"{FirstNames[i % FirstNames.Length]} {LastNames[(i * 7 + i / FirstNames.Length) % LastNames.Length]}";
            if (!usedNames.Add(name)) continue;
            var customer = new Customer
            {
                Id = $"CUS-{customerNo++:00000}",
                FullName = name,
                DateRegistered = today.AddDays(-random.Next(30, 400)),
                HomeBranchId = branches[customers.Count / CustomersPerBranch].Branch.Id
            };
            customers.Add(customer);
            data.Customers.Add(customer);
        }

        if (!data.Users.Any(u => u.Username == "demo.customer"))
        {
            var demoCustomerUser = new User
            {
                Id = $"USR-{userNo++:0000}",
                FullName = "Mark Santos",
                Username = "demo.customer",
                PasswordHash = PasswordHasher.Hash(DemoPassword),
                Role = UserRole.Customer
            };
            var demoCustomer = customers[0];
            demoCustomer.FullName = "Mark Santos";
            demoCustomer.UserId = demoCustomerUser.Id;
            data.Users.Add(demoCustomerUser);
            accounts.Add(new DemoAccount("Customer", "-", "Mark Santos", "demo.customer"));
        }
        Report("Created customers");

        // Recent sales history, per branch
        int queueNo = NextNumber(data.Queue.Select(q => q.Id), "QE-");
        int txnNo = NextNumber(data.Transactions.Select(t => t.Id), "TXN-");
        int payNo = NextNumber(data.Payments.Select(p => p.Id), "PAY-");
        int sortOrder = data.Queue.Select(q => q.SortOrder).DefaultIfEmpty(0).Max();
        var services = data.Services.Where(s => s.IsActive).ToList();
        var mens = services.Where(s => s.Category == "Men's Haircuts").ToList();
        var womens = services.Where(s => s.Category == "Women's Haircuts").ToList();
        var grooming = services.Where(s => s.Category == "Shaving & Grooming").ToList();
        var treatments = services.Where(s => s.Category == "Hair Treatments").ToList();

        foreach (var (branch, seed) in branches)
        {
            var barbers = barbersByBranch[branch.Id];
            var branchCustomers = customers.Where(c => c.HomeBranchId == branch.Id).ToList();
            var manager = data.Employees.OfType<BranchManager>().FirstOrDefault(m => m.BranchId == branch.Id);
            var cashier = data.Employees.OfType<Cashier>().FirstOrDefault(c => c.BranchId == branch.Id);
            if (barbers.Count == 0 || cashier == null) { Report($"Skipped history for {branch.Name}"); continue; }

            // Exactly 20 past sales per branch, spread over the last 30 days.
            const int SalesPerBranch = 20;
            var start = branch.DateCreated.Date > today.AddDays(-30) ? branch.DateCreated.Date : today.AddDays(-30);
            int span = Math.Max(1, (today - start).Days);
            var visitTimes = Enumerable.Range(0, SalesPerBranch)
                .Select(_ => start.AddDays(random.Next(span)).AddMinutes(random.Next(9 * 60, 19 * 60)))
                .OrderBy(t => t).ToList();
            var numberByDay = new Dictionary<DateTime, int>();

            foreach (var created in visitTimes)
            {
                var day = created.Date;
                int number = numberByDay[day] = numberByDay.GetValueOrDefault(day) + 1;
                {
                    var customer = branchCustomers[random.Next(branchCustomers.Count)];
                    var picked = PickServices(random, mens, womens, grooming, treatments);
                    var barber = barbers[random.Next(barbers.Count)];
                    var entry = new QueueEntry
                    {
                        Id = $"QE-{queueNo++:000000}",
                        BranchId = branch.Id,
                        QueueNumber = $"Q{number:000}",
                        BusinessDate = day,
                        CustomerId = customer.Id,
                        CustomerName = customer.FullName,
                        ServiceIds = picked.Select(s => s.Id).ToList(),
                        BarberId = barber.Id,
                        SortOrder = ++sortOrder,
                        CreatedAt = created,
                        CreatedByUserId = owner.Id,
                        AssignedAt = created.AddMinutes(2)
                    };
                    data.Queue.Add(entry);

                    entry.AcceptedAt = created.AddMinutes(random.Next(3, 15));
                    entry.StartedAt = entry.AcceptedAt.Value.AddMinutes(random.Next(1, 20));
                    entry.CompletedAt = entry.StartedAt.Value.AddMinutes(picked.Sum(s => s.DurationMinutes) + random.Next(-5, 11));
                    entry.Status = QueueStatus.Paid;

                    var txn = new Transaction
                    {
                        Id = $"TXN-{txnNo++:00000}",
                        BranchId = branch.Id,
                        QueueEntryId = entry.Id,
                        QueueNumber = entry.QueueNumber,
                        CustomerId = customer.Id,
                        CustomerName = customer.FullName,
                        BarberId = barber.Id,
                        BarberName = data.Users.First(u => u.Id == barber.UserId).FullName,
                        Items = picked.Select(s => new TransactionItem { ServiceId = s.Id, ServiceName = s.Name, Category = s.Category, Price = s.Price }).ToList(),
                        CreatedAt = entry.CompletedAt.Value.AddMinutes(1),
                        CreatedByUserId = cashier.UserId
                    };
                    if (random.Next(100) < 6)
                    {
                        txn.DiscountType = DiscountType.SeniorCitizen;
                        txn.DiscountNote = $"SC-{random.Next(100000, 999999)}";
                        txn.DiscountAmount = Math.Round(picked.Sum(s => s.Price) * 0.20m, 2);
                    }
                    txn.Recalculate();

                    var method = PickMethod(random);
                    var paidAt = txn.CreatedAt.AddMinutes(random.Next(1, 5));
                    decimal received = method == PaymentMethod.Cash ? RoundUpCash(txn.Total, random) : txn.Total;
                    var payment = new Payment
                    {
                        Id = $"PAY-{payNo++:00000}",
                        TransactionId = txn.Id,
                        BranchId = branch.Id,
                        Method = method,
                        AmountDue = txn.Total,
                        AmountReceived = received,
                        Change = received - txn.Total,
                        ReferenceNumber = method == PaymentMethod.Cash ? null : $"{method.ToString().ToUpperInvariant()[..2]}{random.NextInt64(1_000_000_000, 9_999_999_999)}",
                        ReceivedByUserId = cashier.UserId,
                        PaidAt = paidAt
                    };
                    txn.Status = PaymentStatus.Paid;
                    txn.PaidAt = paidAt;
                    txn.PaymentId = payment.Id;
                    entry.TransactionId = txn.Id;

                    if (random.Next(100) < 5 && manager != null)
                    {
                        txn.Status = PaymentStatus.Refunded;
                        txn.ClosedAt = paidAt.AddHours(1);
                        txn.ClosedByUserId = cashier.UserId;
                        txn.ApprovedByUserId = manager.UserId;
                        txn.CloseReason = "Customer dissatisfied with service";
                        payment.Status = PaymentStatus.Refunded;
                        payment.RefundedAt = txn.ClosedAt;
                    }
                    data.Transactions.Add(txn);
                    data.Payments.Add(payment);
                }
            }

            SeedAttendance(data, branch, today, random);
            Report($"Generated history for {branch.Name}");
        }

        data.Save();
        return accounts;
    }

    private static void SeedAttendance(DataManager data, Branch branch, DateTime today, Random random)
    {
        int attendanceNo = NextNumber(data.Attendance.Select(a => a.Id), "ATT-");
        foreach (var employee in data.Employees.Where(e => e.BranchId == branch.Id))
        {
            for (int d = 14; d >= 0; d--)
            {
                var day = today.AddDays(-d);
                if (day.DayOfWeek == DayOfWeek.Sunday && d > 0) continue;
                var clockIn = day.AddHours(8).AddMinutes(random.Next(40, 75));
                data.Attendance.Add(new Attendance
                {
                    Id = $"ATT-{attendanceNo++:000000}",
                    EmployeeId = employee.Id,
                    BranchId = branch.Id,
                    Date = day,
                    ClockIn = d == 0 ? DateTime.Now.AddHours(-1) : clockIn,
                    ClockOut = d == 0 ? null : day.AddHours(18).AddMinutes(random.Next(0, 45))
                });
            }
        }
    }

    private static List<Service> PickServices(Random random, List<Service> mens, List<Service> womens, List<Service> grooming, List<Service> treatments)
    {
        var picked = new List<Service>();
        int roll = random.Next(100);
        if (roll < 58) picked.Add(mens[random.Next(mens.Count)]);
        else if (roll < 80) picked.Add(womens[random.Next(womens.Count)]);
        else if (roll < 90) picked.Add(grooming[random.Next(grooming.Count)]);
        else picked.Add(treatments[random.Next(treatments.Count)]);

        if (roll < 58 && random.Next(100) < 35) picked.Add(grooming[random.Next(grooming.Count)]);
        if (roll is >= 58 and < 80 && random.Next(100) < 15) picked.Add(treatments[random.Next(treatments.Count)]);
        return picked;
    }

    private static PaymentMethod PickMethod(Random random)
    {
        int roll = random.Next(100);
        return roll < 55 ? PaymentMethod.Cash : roll < 85 ? PaymentMethod.GCash : roll < 97 ? PaymentMethod.Maya : PaymentMethod.Other;
    }

    private static decimal RoundUpCash(decimal total, Random random)
    {
        decimal[] notes = { 50m, 100m, 500m, 1000m };
        var note = notes[random.Next(notes.Length)];
        return Math.Ceiling(total / note) * note;
    }

    private static int NextNumber(IEnumerable<string> ids, string prefix)
    {
        var next = DataManager.NextId(ids, prefix, 1);
        return int.Parse(next[prefix.Length..]);
    }
}
