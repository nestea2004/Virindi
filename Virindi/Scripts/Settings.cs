using Godot;

namespace Virindi;

/// <summary>What the client remembers between runs. Passwords are not here: a kept one is sealed in user://accounts.json (SavedAccounts).</summary>
public sealed class Settings
{
    private const string FilePath = "user://settings.cfg";

    public string Host { get; set; } = ""; // the player's own server, typed or picked from the server list
    public int Port { get; set; } = 9000;
    public string Account { get; set; } = "";
    public string AcFolder { get; set; } = @"C:\Turbine\Asheron's Call"; // the usual install folder
    /// <summary>The chosen server's name from the server list (display only), or "" for a typed address.</summary>
    public string ServerName { get; set; } = "";
    /// <summary>Favourite servers, as <see cref="AcClient.Core.Servers.ServerFavorites.Save"/> writes them.</summary>
    public string[] Favorites { get; set; } = [];
    /// <summary>Dual logging: more than one Virindi may log in at once (each with its own account).</summary>
    public bool AllowDualLog { get; set; }

    public static Settings Load()
    {
        var config = new ConfigFile();
        var settings = new Settings();
        if (config.Load(FilePath) != Error.Ok) return settings;
        settings.Host = (string)config.GetValue("server", "host", settings.Host);
        settings.Port = (int)config.GetValue("server", "port", settings.Port);
        settings.Account = (string)config.GetValue("server", "account", settings.Account);
        settings.AcFolder = (string)config.GetValue("client", "ac_folder", settings.AcFolder);
        settings.ServerName = (string)config.GetValue("server", "name", settings.ServerName);
        settings.Favorites = config.GetValue("server", "favorites", System.Array.Empty<string>()).AsStringArray();
        settings.AllowDualLog = (bool)config.GetValue("client", "allow_dual_log", settings.AllowDualLog);
        return settings;
    }

    public void Save()
    {
        var config = new ConfigFile();
        config.Load(FilePath); // keep the sections GameSettings stores in the same file
        config.SetValue("server", "host", Host);
        config.SetValue("server", "port", Port);
        config.SetValue("server", "account", Account);
        config.SetValue("client", "ac_folder", AcFolder);
        config.SetValue("server", "name", ServerName);
        config.SetValue("server", "favorites", Favorites);
        config.SetValue("client", "allow_dual_log", AllowDualLog);
        config.Save(FilePath);
    }
}
