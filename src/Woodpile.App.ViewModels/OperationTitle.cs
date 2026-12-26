namespace Woodpile.App.ViewModels;

public sealed record OperationTitle(string Verb, string Subject, string Connector, string Target)
{
    public string Text => string.Join(' ', new[] { Verb, Subject, Connector, Target }.Where(part => part.Length > 0));
}
