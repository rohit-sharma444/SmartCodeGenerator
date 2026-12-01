using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Commands;

/// <summary>
/// Help for the commands the CLI host handles before recognition: they have no IntentType and no
/// command definition (undo, batch, history, ai, build app and its review loop, and the like).
/// <see cref="CommandRegistry.HelpEntries"/> merges them with the definitions' help by
/// <see cref="CommandInfo.HelpOrder"/>.
/// </summary>
public static class HostCommands
{
    public static IReadOnlyList<CommandInfo> Help { get; } =
    [
        new()
        {
            HelpOrder = 530,
            Category = "Utility",
            Command = "status",
            Description = "Reports the version, whether colour is on, the workspace, the projects found and which is selected, any loaded rules, the AI state, and the Wikipedia store and its updater service. Startup prints only what is wrong; this prints everything.",
            Example = "status"
        },
        new()
        {
            HelpOrder = 540,
            Category = "Utility",
            Command = "undo",
            Description = "Reverses the last command that changed something: its files, the validation rules and the current project. "
                        + "A whole batch or build app is one step. This session only, up to 50 steps; refuses, naming the file, "
                        + "if you have edited one it would restore. Off for a workspace of more than "
                        + "5,000 files or 200 MB. Loading another folder starts a new history. The "
                        + "chat page has Undo and Redo buttons, with a history of its own.",
            Example = "undo"
        },
        new()
        {
            HelpOrder = 550,
            Category = "Utility",
            Command = "redo",
            Description = "Puts back what undo reversed. The next command that changes something clears it.",
            Example = "redo"
        },
        new()
        {
            HelpOrder = 560,
            Category = "Class",
            Command = "show relationships",
            Description =
                "Draws the classes in the workspace and what each one is related to, as boxes and "
                + "arrows on a page in the browser. A relationship is a pair - an int <Target>Id "
                + "and a property typed as that class - so a class carrying only one half of it is "
                + "drawn apart, which is what the tool offers to finish. Classes related to "
                + "nothing are shown too rather than hidden. Aliases: show relationship, list "
                + "relationships, relationships. A piped run gets the same answer as lines.",
            Example = "show relationships"
        },
        new()
        {
            HelpOrder = 570,
            Category = "Utility",
            Command = "chat",
            Description =
                "Opens a page in the browser where every command except 'build app', 'batch', "
                + "'demo' and 'chat' can be run in a conversation: a command's whole output appears below what "
                + "you typed, tinted green when it worked, red when it failed and amber when the "
                + "words were not understood. The header says which solution is loaded and which "
                + "project the next command will act on, and 'Load' points the whole session - "
                + "console included - at another .sln, .slnx, .csproj or folder. The box completes "
                + "from the command catalog as you type, and shares its history with the prompt. "
                + "Typing exit there ends the chat session only, not the console. "
                + "Closing the tab ends the session. Alias: ui. Piped runs and CG_NO_WEB=1 keep "
                + "the console.",
            Example = "chat"
        },
        new()
        {
            HelpOrder = 580,
            Category = "Utility",
            Command = "batch",
            Description = "Enter several commands, review what was detected, then run only the approved ones.",
            Example = "batch"
        },
        new()
        {
            HelpOrder = 590,
            Category = "Utility",
            Command = "run <file>",
            Description = "Runs a script of commands (.cgs) saved with save session or written by hand: every line, or none if one fails. "
                        + "Blank lines and lines starting with # are skipped. Only the commands the "
                        + "prompt runs one at a time, and build app blocks that end with approve or "
                        + "cancel, can be in a script; undo, batch, demo, chat, exit and the like are "
                        + "refused before anything runs. One undo reverses the whole run.",
            Example = "run library.cgs"
        },
        new()
        {
            HelpOrder = 600,
            Category = "Utility",
            Command = "save session <file> [replace]",
            Description = "Saves this session's commands that worked and changed something, as a script for run. "
                        + "A line a script cannot replay - a build app chosen on the page, a line only "
                        + "the AI could read, a relationship set from the offer, demo - is saved as a "
                        + "# note. Won't overwrite a file unless you add replace.",
            Example = "save session library.cgs"
        },
        new()
        {
            HelpOrder = 610,
            Category = "Utility",
            Command = "demo",
            Description = "Runs a short guided walkthrough: creates a small project, adds a class with two validation rules, generates the validator and shows the result. Asks before writing anything, and names the folder it creates so you can delete it afterwards.",
            Example = "demo"
        },
        new()
        {
            HelpOrder = 620,
            Category = "Utility",
            Command = "exit",
            Description = "Exits the application. Alias: quit. In the chat page it ends the chat session only.",
            Example = "exit"
        },
        new()
        {
            HelpOrder = 630,
            Category = "Utility",
            Command = "clear",
            Description = "Clears the screen (history is kept). Alias: cls.",
            Example = "clear"
        },
        new()
        {
            HelpOrder = 640,
            Category = "Utility",
            Command = "cls",
            Description = "Alias for clear (clears the screen; history is kept).",
            Example = "cls"
        },
        new()
        {
            HelpOrder = 650,
            Category = "Utility",
            Command = "history",
            Description = "Lists the last 20 commands (not itself recorded).",
            Example = "history"
        },
        // Handled in the CLI beside history and clear, so these have no IntentType and
        // no LiteralCommandTable entry. They are listed here because help is the command
        // catalog users read, not a mirror of the parser.
        new()
        {
            HelpOrder = 740,
            Category = "AI",
            Command = "ai status",
            Description = "Reports whether AI command recognition is on, the model and index in "
                        + "use, both confidence gates, and how many decisions have been logged. "
                        + "Plain 'ai' does the same.",
            Example = "ai status"
        },
        new()
        {
            HelpOrder = 750,
            Category = "AI",
            Command = "ai enable",
            Description = "Turns AI recognition back on in ai.json. On by default. Restart the CLI "
                        + "afterwards to load the model; it rebuilds its own index.",
            Example = "ai enable"
        },
        new()
        {
            HelpOrder = 760,
            Category = "AI",
            Command = "ai disable",
            Description = "Turns AI recognition off. Command recognition returns to the "
                        + "rule-based path exactly as it behaves with AI absent.",
            Example = "ai disable"
        },
        new()
        {
            HelpOrder = 770,
            Category = "AI",
            Command = "ai reindex",
            Description = "Rebuilds the phrase index from the current commands. The CLI does this "
                        + "itself at startup; run it only when 'ai status' reports REINDEX REQUIRED.",
            Example = "ai reindex"
        },
        new()
        {
            HelpOrder = 780,
            Category = "AI",
            Command = "ai mode <retrieval|generative|hybrid>",
            Description = "Sets how AI reads unrecognized input. Only retrieval works today; "
                        + "generative and hybrid are declined until a later phase.",
            Example = "ai mode retrieval"
        },
        new()
        {
            HelpOrder = 790,
            Category = "AI",
            Command = "ai why",
            Description = "Explains the last AI reading: what you typed, how it was read, the "
                        + "supporting examples, and whether you accepted it.",
            Example = "ai why"
        },
        new()
        {
            HelpOrder = 800,
            Category = "Build App",
            Command = "build app: <description>",
            Description = "Describes a system in plain English. Classes are found from a local Ollama model, "
                        + "then the Wikipedia store, then the 25 built-in domains, then Wikipedia online. "
                        + "Interactively this opens a "
                        + "workflow page in the browser — the console prints the address and "
                        + "waits — where the rest of the build happens: application type, data, "
                        + "look, domain discovery, model review, generate-and-build, then running "
                        + "the finished application. Every step that takes a while says what it is "
                        + "doing and how long it has been doing it, and the compiler's output "
                        + "appears line by line as it builds. "
                        + "Piped runs are unchanged, and CG_NO_WEB=1 keeps the console wizard.",
            Example = "build app: a library that lends books to members"
        },
        new()
        {
            HelpOrder = 810,
            Category = "Build App",
            Command = "build app",
            Description = "Starts the same flow with nothing filled in. Interactively it opens a "
                        + "workflow page in the browser drawn as ten connected stages, ending "
                        + "in one that starts the application it just built. The stages are the "
                        + "navigation: each box shows the answer it holds, the box being answered "
                        + "carries the step forward and an arrow back one stage, the next box "
                        + "lights up when that step is ready, and clicking a finished box goes back "
                        + "to change it — there are no Back and Next buttons. Generate and Run stay "
                        + "disabled until the project has actually been written. Review classes "
                        + "is where the model is corrected: every class can be renamed or removed "
                        + "and every property renamed, retyped or deleted, on the card itself; a class "
                        + "or a field can be added, and a suggestion promoted to a class. "
                        + "Output, the stage after it, draws how the classes connect and "
                        + "states in one table the "
                        + "screen each class will get — master, transaction, or the transaction a "
                        + "line is edited inside — and lets you change it before anything is "
                        + "written. Entry Template, the stage after that, chooses how a "
                        + "business-shell entry form arranges its fields, when the target is wpf "
                        + "and the layout is business. A long step "
                        + "reports its progress as it works, "
                        + "and changing the description or the data source asks first, because "
                        + "it discards the model that was discovered from the old one; Cancel asks "
                        + "the same way once there is an answer to lose. The panel that opens holds "
                        + "the keyboard and Enter takes the step it offers — never Generate or Run, "
                        + "which stay deliberate clicks. A named data file is summarised — how "
                        + "many rows and columns — before anything is built from it; a step that "
                        + "fails says why and stays clickable rather than ending the run; the "
                        + "application the last stage starts can be stopped from the page; and the "
                        + "console signs off with the `build app:` line that would do the same run "
                        + "again. Two tabs on "
                        + "the same workflow stay in step, and closing the last one ends the "
                        + "command. Piped runs skip both the page and the wizard and go straight "
                        + "to the review loop; CG_NO_WEB=1 keeps the console wizard.",
            Example = "build app"
        },
        new()
        {
            HelpOrder = 820,
            Category = "Build App",
            Command = "build app (with an unfinished build in the workspace)",
            Description = "Offers the build you left. Closing the browser tab no longer "
                        + "loses the work: the answers and the reviewed model - renames, "
                        + "added and removed fields, promoted suggestions, the "
                        + "master/transaction split - are saved to "
                        + ".codegen/build-in-progress.json after every change, and the next "
                        + "interactive run in that workspace offers to resume, start fresh "
                        + "or discard. Enter starts fresh and deletes nothing - that fresh "
                        + "run is not saved as you go, so the build you left is still offered "
                        + "next time. Your DATA is "
                        + "not saved, only where it came from, so the source is re-read on "
                        + "resume; a file that has moved, or a SQL connection string (which "
                        + "is never saved), opens the data stage instead of failing. A "
                        + "finished or cancelled build clears the snapshot; one abandoned by "
                        + "closing the tab keeps it. Piped runs neither write one nor read "
                        + "one.",
            Example = "build app"
        },
        new()
        {
            HelpOrder = 830,
            Category = "Build App",
            Command = "build app: <description> from <format> <location>",
            Description = "Builds the model from existing data with no prompts when piped; "
                        + "interactively the file is already answered and the workflow page opens "
                        + "on what is left. Formats: csv, txt, json, excel, sql (also typed as tsv, xlsx, "
                        + "sqlserver and the like). A relative path is looked for in the workspace first. For sql the "
                        + "location is a SQL Server connection string rather than a path. Add "
                        + "'normalize' to apply every normalization change the data needs.",
            Example = "build app: order tracking from csv D:\\data\\orders.csv normalize"
        },
        new()
        {
            HelpOrder = 840,
            Category = "Build App",
            Command = "build app: <description> from sql \"<connection>\" [tables <A,B>]",
            Description = "Builds the model from a SQL Server database. Interactively the "
                        + "Data stage lists the tables with their column and row counts and "
                        + "you tick the ones you want; nothing is read until you take the "
                        + "step, and up to 100,000 rows of each table you ticked are then "
                        + "read - a bigger table is read that far and the build says so, and "
                        + "any rule offered from it says it came from the rows read. The rows "
                        + "SEEDED into the generated project are capped per class, and the "
                        + "build says that too. "
                        + "'tables "
                        + "A,B,C' names them for a piped run, and naming none reads them all. "
                        + "Column types come from the database instead of being inferred from "
                        + "the text, and declared foreign keys become relationships rather "
                        + "than being guessed from column names. A bigint column becomes int, "
                        + "a uniqueidentifier becomes string and a time becomes string (hh:mm:ss); "
                        + "each is reported. Composite "
                        + "foreign keys are skipped. Any password in the connection string is "
                        + "masked wherever the run is echoed back, so the replay line needs "
                        + "the password typed in again before it will run.",
            Example = "build app: a shop from sql \"Server=.;Database=Shop\" tables Customer"
        },
        new()
        {
            HelpOrder = 850,
            Category = "Build App",
            Command = "build app: <description> [customization options]",
            Description = "Customizes the generated application. Options go LAST on the line, "
                        + "after any data source: company \"<name>\" sets the company (used in "
                        + "the project metadata, the window title and a copyright header); "
                        + "theme light|dark and accent #rrggbb colour the desktop front ends; "
                        + "icon <path> supplies a .ico or .png; title \"<pattern>\" overrides the "
                        + "window title, where {company} and {app} are substituted; "
                        + "namespace <prefix> puts the generated code under that namespace root "
                        + "(CodisLtd.Shop), leaving the project and assembly names alone, and "
                        + "namespace none clears a remembered prefix; "
                        + "layout tabs|sidebar|master-detail|dashboard|business chooses the shape "
                        + "of the window (wpf and winforms only); business is the default and is "
                        + "the shell with a dashboard home, a rail grouped into masters and "
                        + "transactions, and an editor for every record; the web app is always "
                        + "that shell, which is why naming a layout does not apply to it. "
                        + "entry-template classic|grouped|tabbed|two-column|split|ribbon chooses "
                        + "how a business-shell entry form arranges its fields (wpf only, for now, "
                        + "and only when the layout is business); grouped is the default. A "
                        + "layout you chose on an earlier interactive run is remembered in "
                        + ".codegen/app-profile.json and kept, default or not, so a run that "
                        + "is using a remembered one says so and names the file.",
            Example = "build app: a shop company \"Codis Ltd\" namespace CodisLtd theme dark"
        },
        new()
        {
            HelpOrder = 860,
            Category = "Build App",
            Command = "build app: <description> [novalidation] [logging] [noseed] [nologin]",
            Description = "Chooses which optional layers are generated. 'novalidation' omits the "
                        + "per-model validators and the field, entity and business checks; the "
                        + "permission matrix is always generated, because turning validation off "
                        + "must not turn permissions off; 'logging' adds a "
                        + "logging layer (off by default); 'noseed' omits the sample seed rows "
                        + "(rows imported from your own data file are unaffected); 'nologin' "
                        + "omits the login screen, the user accounts and the Users screen, "
                        + "which an app with screens is given by default. Interactively "
                        + "these are asked by the 'Customize appearance and features?' step, "
                        + "which remembers your answers in .codegen/app-profile.json.",
            Example = "build app: a shop novalidation logging noseed nologin"
        },
        new()
        {
            HelpOrder = 870,
            Category = "Build App",
            Command = "build app: <description> [transactions <A,B>] [masters <A,B>]",
            Description = "Overrules how the generator split your model into screens. It "
                        + "decides by itself which classes are transactions (a class with a "
                        + "foreign key AND either a date of its own or a transactional name) "
                        + "and which are masters (everything else); these name the ones it got "
                        + "wrong. Comma-joined with no spaces, or quoted. Naming a line entity "
                        + "as a master gives it a screen of its own instead of editing it "
                        + "inside its parent. Interactively you need name nothing: the workflow "
                        + "page's Output stage states the screen each class will get, in "
                        + "one table, and lets you change it there - which is the first "
                        + "point at which you know what the classes are called. A line names the "
                        + "transaction it is edited inside and offers one button to pull it out. "
                        + "Only the classes you move are recorded, so the run's command line "
                        + "names those and no others.",
            Example = "build app: a shop transactions Order,Invoice masters Region"
        },
        // The rest of this category is only valid at the review-loop prompt that
        // `build app:` opens, not at the main CodeGenerator prompt.
        new()
        {
            HelpOrder = 880,
            Category = "Build App",
            Command = "approve [target] [sqlite]",
            Description = "Review loop: generates the app using the type chosen at the start. "
                        + "Type ? or help there for its commands. "
                        + "Name a target to override it: wpf (default), winforms, console, webapi, "
                        + "blazor, classlib, worker. Add 'sqlite' for EF Core persistence (JSON is the "
                        + "default; the wpf and winforms targets are JSON-only). Alias: a.",
            Example = "approve webapi sqlite"
        },
        new()
        {
            HelpOrder = 890,
            Category = "Build App",
            Command = "approve (when the app already exists)",
            Description = "Offers to add only what is new. When the project folder already "
                        + "holds a generated app, the guard reads the classes already there "
                        + "and compares them with the model you just reviewed: it has 8 "
                        + "class(es), this model has 10, of which 2 are new. Answering a "
                        + "writes those 2 classes and the files that list the entities so "
                        + "their screens appear - and nothing else, so every other generated "
                        + "file is left byte-identical. The run says how many files it did "
                        + "not touch. A class that exists with DIFFERENT fields is named and "
                        + "left alone: adding will not reconcile it, overwriting would. Your "
                        + ".Custom.cs validator rules are never overwritten - which is also "
                        + "why an app generated before the validation pipeline needs one hand "
                        + "edit: its kept stub still declares the old ValidateCustom hook, so "
                        + "the run names each such file and the line to put in it, and the "
                        + "project will not compile until you change them. a is offered "
                        + "only when something really is new, Enter still cancels, and a "
                        + "piped run overwrites in silence as it always has.",
            Example = "approve wpf"
        },
        new()
        {
            HelpOrder = 900,
            Category = "Build App",
            Command = "add <name>",
            Description = "Review loop: adds a class to the candidate model. The name keeps the "
                        + "shape you type, so a compound survives; several words become one class "
                        + "name.",
            Example = "add cash register"
        },
        new()
        {
            HelpOrder = 910,
            Category = "Build App",
            Command = "remove <name>",
            Description = "Review loop: removes a class from the candidate model.",
            Example = "remove Reservation"
        },
        new()
        {
            HelpOrder = 920,
            Category = "Build App",
            Command = "rename <old> <new>",
            Description = "Review loop: renames a class in the candidate model.",
            Example = "rename Member Borrower"
        },
        new()
        {
            HelpOrder = 930,
            Category = "Build App",
            Command = "field <class> <name>[:<type>]",
            Description = "Review loop: adds a field to a class. Omit the type to have it inferred; "
                        + "explicit types are string, int, decimal, bool or DateTime.",
            Example = "field Book Title:string"
        },
        new()
        {
            HelpOrder = 940,
            Category = "Build App",
            Command = "unfield <class> <name>",
            Description = "Review loop: removes a field from a class.",
            Example = "unfield Book Title"
        },
        new()
        {
            HelpOrder = 950,
            Category = "Build App",
            Command = "renamefield <class> <old> <new>",
            Description = "Review loop: renames a field, keeping its type, where it came from "
                        + "and the rules proposed for it - which removing it and adding it "
                        + "again would lose.",
            Example = "renamefield Book Name Title"
        },
        new()
        {
            HelpOrder = 960,
            Category = "Build App",
            Command = "retype <class> <field> <type>",
            Description = "Review loop: changes a field's type to string, int, decimal, bool "
                        + "or DateTime, or to int?, decimal?, bool? or DateTime? for a field that may be "
                        + "empty (int? to int makes an empty value 0).",
            Example = "retype Book Pages int"
        },
        new()
        {
            HelpOrder = 970,
            Category = "Build App",
            Command = "why [name]",
            Description = "Review loop: explains what discovery decided. Bare, it reports every "
                        + "decision grouped by outcome; with a name, it shows that name's whole "
                        + "trail — the stage, the reason and the evidence behind each step.",
            Example = "why Cash register"
        },
        new()
        {
            HelpOrder = 980,
            Category = "Build App",
            Command = "rules",
            Description = "Review loop: lists every validation rule your data supports, numbered, "
                        + "with the evidence for each and whether it is accepted. None is applied "
                        + "until you accept it.",
            Example = "rules"
        },
        new()
        {
            HelpOrder = 990,
            Category = "Build App",
            Command = "accept <n>",
            Description = "Review loop: accepts a rule `rules` listed, by its number, or `accept "
                        + "all` for every one.",
            Example = "accept 2"
        },
        new()
        {
            HelpOrder = 1000,
            Category = "Build App",
            Command = "unaccept <n>",
            Description = "Review loop: takes an accepted rule back, by number, or `unaccept all` "
                        + "for every one.",
            Example = "unaccept 2"
        },
        new()
        {
            HelpOrder = 1010,
            Category = "Build App",
            Command = "order status <values> in <class>",
            Description = "Review loop: for a class with an accepted status proposal, states its "
                        + "discovered values IN ORDER, comma-joined and naming every one exactly "
                        + "once, so a rule can tell an earlier stage of a workflow from a later one.",
            Example = "order status Draft,Approved,Shipped in Order"
        },
        new()
        {
            HelpOrder = 1020,
            Category = "Build App",
            Command = "final status <values> in <class>",
            Description = "Review loop: for a class with an accepted status proposal, marks which "
                        + "of its discovered values are FINAL — no further transition is expected "
                        + "from them.",
            Example = "final status Cancelled,Delivered in Order"
        },
        new()
        {
            HelpOrder = 1030,
            Category = "Build App",
            Command = "cancel",
            Description = "Review loop: abandons the model without generating anything. Alias: c.",
            Example = "cancel"
        },
    ];
}
