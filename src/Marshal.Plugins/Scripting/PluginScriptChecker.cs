using System.Text.RegularExpressions;
using Acornima;
using Acornima.Ast;
using Jint;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// Parses <c>plugin.js</c> and refuses what the sandbox does not support, without running anything. The syntax tree is
/// walked with an own stack: the source is not approved yet and may be nested to overflow a recursive walk.
/// </summary>
internal static partial class PluginScriptChecker
{
    private const int MaxDepth = 256;
    private const string OneFile = "A plugin script is one file: import, re-exports and import.meta are not supported.";
    private const string NoAsync = "async functions and await are not supported; marshal.http answers directly.";

    public static PluginScriptParse Parse(string source, IReadOnlyCollection<string> tools, TimeSpan regexTime)
    {
        Prepared<Module> module;
        try
        {
            module = Engine.PrepareModule(source, PluginManifest.ScriptFileName, new ModulePreparationOptions
            {
                FoldConstants = false,
                ParsingOptions = new ModuleParsingOptions { RegexTimeout = regexTime, CompileRegex = false },
            });
        }
        catch (ScriptPreparationException exception)
        {
            return new PluginScriptParse(null, [Describe(exception)]);
        }

        var problems = new List<PluginProblem>();
        CheckSyntax(module.Program!, problems);
        if (problems.Count == 0)
        {
            CheckExports(module.Program!, tools, problems);
        }

        return problems.Count == 0 ? new PluginScriptParse(new PluginScript(module), []) : new PluginScriptParse(null, problems);
    }

    private static void CheckSyntax(Module module, List<PluginProblem> problems)
    {
        var pending = new Stack<(Node Node, int Depth)>([(module, 0)]);
        while (pending.TryPop(out (Node Node, int Depth) entry))
        {
            if (entry.Depth > MaxDepth)
            {
                problems.Add(At(entry.Node, "The code is nested too deeply."));
                return;
            }

            if (Forbidden(entry.Node) is { } message)
            {
                problems.Add(At(entry.Node, message));
            }

            foreach (Node child in entry.Node.ChildNodes)
            {
                pending.Push((child, entry.Depth + 1));
            }
        }

        problems.Sort((a, b) => (a.Line, a.Column).CompareTo((b.Line, b.Column)));
    }

    private static string? Forbidden(Node node) => node switch
    {
        ImportDeclaration or ImportExpression or ExportAllDeclaration or ExportNamedDeclaration { Source: not null } => OneFile,
        MetaProperty { Meta.Name: "import" } => OneFile,
        IFunction { Async: true } or AwaitExpression or ForOfStatement { Await: true } => NoAsync,
        // Jint does not count nested generators in its call depth; a stack overflow would end Marshal.
        IFunction { Generator: true } => "Generator functions are not supported.",
        BigIntLiteral => "BigInt numbers are not supported.",
        _ => null,
    };

    private static void CheckExports(Module module, IReadOnlyCollection<string> tools, List<PluginProblem> problems)
    {
        var declared = new Dictionary<string, Node?>(StringComparer.Ordinal);
        var exports = new Dictionary<string, (string Local, Node Node)>(StringComparer.Ordinal);
        foreach (Statement statement in module.Body)
        {
            foreach ((string name, Node? value) in Declarations(statement is ExportNamedDeclaration export ? export.Declaration : statement))
            {
                declared[name] = value;
                if (statement is ExportNamedDeclaration)
                {
                    exports[name] = (name, statement);
                }
            }

            if (statement is ExportNamedDeclaration { Declaration: null } list)
            {
                foreach (ExportSpecifier specifier in list.Specifiers)
                {
                    exports[Name(specifier.Exported)] = (Name(specifier.Local), specifier);
                }
            }
        }

        foreach (string tool in tools)
        {
            if (!exports.TryGetValue(tool, out (string Local, Node Node) export))
            {
                problems.Add(new PluginProblem(PluginManifest.ScriptFileName, null, null, null, $"The script must export a function named '{tool}'."));
            }
            else if (declared.GetValueOrDefault(export.Local) is not IFunction)
            {
                problems.Add(At(export.Node, $"The export '{tool}' must be a function."));
            }
        }
    }

    private static IEnumerable<(string Name, Node? Value)> Declarations(Node? statement) => statement switch
    {
        FunctionDeclaration { Id: { } id } function => [(id.Name, function)],
        VariableDeclaration variables => variables.Declarations
            .Where(declarator => declarator.Id is Identifier)
            .Select(declarator => (((Identifier)declarator.Id).Name, (Node?)declarator.Init)),
        _ => [],
    };

    private static string Name(Expression expression) => expression switch
    {
        Identifier identifier => identifier.Name,
        StringLiteral literal => literal.Value,
        _ => "",
    };

    private static PluginProblem At(Node node, string message) =>
        new(PluginManifest.ScriptFileName, null, node.Location.Start.Line, node.Location.Start.Column + 1, message);

    private static PluginProblem Describe(ScriptPreparationException exception)
    {
        if (exception.InnerException is ParseErrorException error)
        {
            return new PluginProblem(PluginManifest.ScriptFileName, null, error.LineNumber, error.Column + 1, $"Syntax error: {Position().Replace(error.Description, "")}");
        }

        return new PluginProblem(PluginManifest.ScriptFileName, null, null, null, "The code is nested too deeply or is not valid JavaScript.");
    }

    [GeneratedRegex(@"\s*\([^()]*:?\d+:\d+\)$")]
    private static partial Regex Position();
}
