using Content.Client.UserInterface.Systems.Chat.Widgets;
using NUnit.Framework;
using Robust.Shared.Utility;

namespace Content.Tests.CMU.Chat;

[TestFixture]
public sealed class CMUChatMessageLabelTest
{
    [TestCase("Short text", false)]
    [TestCase("Bravo squad is moving to the north landing zone.", true)]
    [TestCase("[color=red][bold]Bravo squad is moving to the north landing zone.[/bold][/color]", true)]
    [TestCase("[scramble]Bravo squad is moving to the north landing zone.[/scramble]", false)]
    [TestCase("[cmdlink]Bravo squad is moving to the north landing zone.[/cmdlink]", false)]
    [TestCase("[font]Bravo squad is moving to the north landing zone.[/font]", false)]
    [TestCase("[unknown]Bravo squad is moving to the north landing zone.[/unknown]", false)]
    public void RestrictsSnapshotsToStableText(string markup, bool expected)
    {
        Assert.That(CMUChatMessageLabel.CanCache(FormattedMessage.FromMarkupOrThrow(markup)), Is.EqualTo(expected));
    }
}
