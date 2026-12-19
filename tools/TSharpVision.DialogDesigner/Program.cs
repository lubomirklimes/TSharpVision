using TSharpVision;
using TSharpVision.DialogDesigner;

StreamableRegistration.RegisterAll();

var request = CommandLine.Parse(args);
switch (request.Action)
{
    case CommandLine.Action.Help:
        Console.WriteLine(CommandLine.Usage);
        return 0;
    case CommandLine.Action.Version:
        Console.WriteLine(CommandLine.ProductName + " " + CommandLine.ToolVersion());
        return 0;
    case CommandLine.Action.UsageError:
        Console.Error.WriteLine("error: " + request.Error);
        Console.Error.WriteLine(CommandLine.Usage);
        return 2;
    case CommandLine.Action.Check:
        return CommandLine.Check(request.Script, request.Output, Console.Out, Console.Error);
    default:
        return AppLifecycleGuard.Run(new DialogDesignerApp(request.Script));
}
