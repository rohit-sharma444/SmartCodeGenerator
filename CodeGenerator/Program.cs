using CodeGenerator.App;

// First, before anything prints: the tool emits an em dash in dozens of places and the arrows
// the picker's hint depends on, none of which a legacy code page can render. Best-effort — a
// host that refuses leaves the previous encoding and everything still works.
ConsoleEncoding.UseUtf8();
ConsoleEncoding.UseUtf8Input();

// Answered before the starter is constructed, deliberately: its constructor resolves the
// workspace, scans for projects and loads rules, printing as it goes. A script reading
// `CodeGenerator --version` would otherwise have to strip that noise off the front.
switch (StartupFlags.Parse(args))
{
    case StartupFlag.Version:
        Console.WriteLine(StartupFlags.VersionText());
        return 0;

    case StartupFlag.Help:
        Console.WriteLine(StartupFlags.HelpText());
        return 0;
}

// Ctrl-C asks rather than kills. Before this, a press during a Wikipedia fetch or a build
// terminated the process outright — possibly mid-write, leaving a half-generated project. A second
// press still quits, because a trap with no way out is worse than no trap.
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = !Interrupt.ShouldTerminate();

    if (e.Cancel)
        Console.WriteLine();
};

// After the flags, so --version stays clean: a definition with no help, no handler or a
// mismatched guard prints one error line each, and the tool goes on.
CommandRegistryCheck.Report(Console.Error);

var starter = new CodeGeneratorStarter();

if (args.Length > 0)
{
    // Non-interactive: treat the joined args as a single command and exit.
    var command = string.Join(' ', args);
    var handled = starter.RunOnce(command);
    return handled ? 0 : 1;
}

starter.Run();
return 0;
