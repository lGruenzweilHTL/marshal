using Acornima.Ast;
using Jint;

namespace Marshal.Plugins.Scripting;

/// <summary>A checked script, ready to run any number of times.</summary>
public sealed class PluginScript
{
    internal PluginScript(Prepared<Module> module) => Module = module;

    internal Prepared<Module> Module { get; }
}
