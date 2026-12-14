using Kazo.Os.App.Abstractions;

namespace Kazo.Os.AppSdk.Craft.Tests;

/// <summary>ADR 0293 §1: a format's document icon goes to the file handler of its media type.</summary>
public sealed class CraftDocumentFormatIconTests
{
    [Fact]
    public void A_handler_takes_the_icon_of_its_first_format_that_has_one()
    {
        CraftDocumentFormats formats = new(
        [
            new(".doc", "application/msword", IsDefault: true, IsCopy: false),
            new(".dot", "application/msword", IsDefault: true, IsCopy: false) { Icon = "icons/doc.svg" },
            new(".txt", "text/plain", IsDefault: false, IsCopy: true),
        ]);

        Assert.Equal("icons/doc.svg", Assert.Single(formats.FileHandlers, handler => handler.MediaType == "application/msword").Icon);
        Assert.Null(Assert.Single(formats.FileHandlers, handler => handler.MediaType == "text/plain").Icon);
    }
}
