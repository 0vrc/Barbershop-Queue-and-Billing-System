using System.Text;
using Barbershop.UI;
using Spectre.Console;

namespace Barbershop;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        try { Console.InputEncoding = Encoding.UTF8; } catch (IOException) { }

        if (!AnsiConsole.Profile.Capabilities.Interactive)
        {
            Console.Error.WriteLine("The Barbershop Management System needs an interactive terminal (Windows Terminal, VS Code terminal, or a console window).");
            return 1;
        }

        var system = new BarbershopSystem(ResolveDataDirectory(args));
        try
        {
            AnsiConsole.Status()    
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse("aqua"))
                .Start("Loading barbershop data...", _ => system.Load());

            App.Run(system);
            return 0;
        }
        catch (Exception ex)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[red bold]An unexpected error stopped the application.[/]");
            AnsiConsole.WriteException(ex, ExceptionFormats.ShortenEverything);
            AnsiConsole.MarkupLine($"[grey]Your saved data is in {Markup.Escape(system.Data.DataDirectory)}. Every completed action was already saved.[/]");
            return 1;
        }
    }

    /// <summary>Data folder: "--data &lt;folder&gt;" argument, BARBERSHOP_DATA_DIR variable, or Data next to the program.</summary>
    private static string ResolveDataDirectory(string[] args)
    {
        int index = Array.IndexOf(args, "--data");
        if (index >= 0 && index + 1 < args.Length) return args[index + 1];
        var fromEnvironment = Environment.GetEnvironmentVariable("BARBERSHOP_DATA_DIR");
        return string.IsNullOrWhiteSpace(fromEnvironment) ? Path.Combine(AppContext.BaseDirectory, "Data") : fromEnvironment;
    }
}
