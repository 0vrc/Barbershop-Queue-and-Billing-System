# Barbershop Queue & Billing System

A C# console application for managing a multi-branch barbershop: the walk-in queue, billing, payments and records. All data is saved to local JSON files, so no database is needed.

![image_alt](https://github.com/0vrc/Barbershop-Queue-and-Billing-System/blob/866d04b73961b78c2c8a588adb3c08a4bd45afaa/welcome_dashboard.png)

## Features
- Role-based login: Owner, Branch Manager, Receptionist, Cashier, Barber and Customer
- Queue management with automatic barber assignment and wait-time estimates
- Billing with Senior Citizen, PWD and custom discounts, and Cash, GCash or Maya payments
- Receipts saved as text files
- Sales reports, barber performance and attendance tracking
- Data backup and restore, plus an activity log

## Tech Stack
- C# / .NET 8
- [Spectre.Console](https://spectreconsole.net/) for the console UI
- System.Text.Json for file storage

## Getting Started
1. Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and Visual Studio
2. Clone the repository and open `barbershop.slnx` in Visual Studio
3. Open `Program.cs` and press **F5** to launch
4. On the first launch, create the Business Owner account. You can then load the demo data (3 branches with staff and sample sales). Every demo account uses the password `demo123`.

## Project Structure
```
barbershop/
├── Models/     data classes (User, Employee, QueueEntry, Transaction...)
├── Services/   business logic and file handling
├── UI/         menus and screens
└── Program.cs  entry point
```

Data is stored in a `Data` folder next to the program. Receipts and backups are saved in the `Receipts` and `Backups` folders beside it.
