using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Asks an address and stores it the way the running instance has to use it: an address that points to this machine becomes the
/// host's name (<see cref="LocalAddressRewriter"/>), with a note. Every question for an address of a server that Marshal reaches
/// from its container goes through here, also the ones of services added later.
/// </summary>
internal static class UrlAnswers
{
    public static SetupPart Ask(ISetupPrompter prompter, SetupQuestion question, Action<string> store)
    {
        SetupReply<string> reply = prompter.Ask(question);
        if (reply.IsBack)
            return SetupPart.Back;

        if (reply.Value.Length == 0)
        {
            store("");
            return SetupPart.Next;
        }

        LocalAddressRewriter.Result rewritten = LocalAddressRewriter.Rewrite(reply.Value);
        if (rewritten.Changed)
            prompter.Note(SetupNoteKind.Info, $"{reply.Value} is this machine; inside the container Marshal reaches it as {rewritten.Url}.");
        store(rewritten.Url);
        return SetupPart.Next;
    }
}
