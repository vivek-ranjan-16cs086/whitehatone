namespace Whitehatone.Web.Models;

/// <summary>Shared page header: title on the left, Dashboard → Module → Current breadcrumb on the right.</summary>
public sealed record PageHeader(string Title, string Module, string Url, string Current = "List")
{
    /// <summary>Header for an Add, Edit or View page, whose title starts with that word.</summary>
    public static PageHeader Form(object? title, string module, string url)
    {
        var text = title?.ToString() ?? module;
        return new(text, module, url, text.Split(' ')[0]);
    }
}
