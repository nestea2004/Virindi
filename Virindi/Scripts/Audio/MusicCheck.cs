using AcClient.Core.World.Map;
using Godot;

namespace Virindi.Audio;

/// <summary>"--music-check" (offline): walks the music player through places and says what plays at each.</summary>
public partial class MusicCheck : Node
{
    public override async void _Ready()
    {
        var music = new MusicPlayer();
        AddChild(music);
        async Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        void Say(string when) => GD.Print($"[music] {when}: {(music.Playing is { } f ? System.IO.Path.GetRelativePath(ProjectSettings.GlobalizePath(MusicPlayer.Folder), f) : "nothing")} at {music.Position:F1}s");
        await Wait(1.5); Say("login");
        music.At(MusicPlace.Town); await Wait(3); Say("town");
        music.Fought(); await Wait(1.5); Say("fight");
        music.At(MusicPlace.Wilderness); await Wait(2); Say("wilds, still fighting");
        await Wait(12); Say("wilds, quiet");
        music.At(MusicPlace.Town); await Wait(2); Say("town, just arrived");
        await Wait(3.5); Say("town, stayed");
        music.At(MusicPlace.Dungeon); await Wait(6); Say("dungeon");
        GD.Print("[music] " + music.Command("next")); await Wait(1); Say("after next");
        float volume = GameSettings.Current.MusicVolume;
        GameSettings.Current.MusicVolume = 0; await Wait(3.5); Say("slider at 0"); GD.Print("[music] " + music.Command(""));
        GameSettings.Current.MusicVolume = volume; await Wait(1.5); Say("slider back");
        GetTree().Quit();
    }
}
