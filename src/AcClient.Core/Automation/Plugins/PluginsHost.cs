using AcClient.Core.Messages;

namespace AcClient.Core.Automation;

public enum TradeAction { Open, Close, Decline, Reset }

/// <summary>What plugins need of the game beyond what the macros use.</summary>
public partial interface IBotHost
{
    /// <summary>Every message from the server, before anything here has read it. Any thread.</summary>
    event Action<GameMessage>? PluginsMessage;
    /// <param name="who">The player to trade with (Open only).</param>
    void PluginsTrade(TradeAction action, uint who = 0);
    /// <summary>Takes <paramref name="amount"/> off a stack and puts them in a container's slot.</summary>
    void PluginsSplit(uint stack, uint container, int slot, int amount);
}

public sealed partial class GameClientBotHost
{
    public event Action<GameMessage>? PluginsMessage
    {
        add => Client.MessageReceived += value;
        remove => Client.MessageReceived -= value;
    }

    public void PluginsTrade(TradeAction action, uint who = 0)
    {
        switch (action)
        {
            case TradeAction.Open: Client.OpenTrade(who); break;
            case TradeAction.Close: Client.CloseTrade(); break;
            case TradeAction.Decline: Client.DeclineTrade(); break;
            case TradeAction.Reset: Client.ResetTrade(); break;
        }
    }

    public void PluginsSplit(uint stack, uint container, int slot, int amount) => Client.SplitStack(stack, container, slot, amount);
}
