namespace AcClient.Core.Tests.Automation;

/// <summary>The meta part of the pretend game: chat lines a meta sends are recorded, and a vendor can be "open".</summary>
public sealed partial class FakeBotHost
{
    public bool MetaVendorOpen { get; set; }

    public bool MetaChat(string line)
    {
        Sent.Add("Chat " + line);
        return true;
    }
}
