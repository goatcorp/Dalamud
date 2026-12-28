using Dalamud.Audio;
using Dalamud.Audio.Internal;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Config;
using Dalamud.Plugin.SelfTest;
using Dalamud.Utility;

namespace Dalamud.Interface.Internal.Windows.SelfTest.Steps;

/// <summary>
/// Test of the volumes read from the game.
/// </summary>
internal class AudioVolumeSelfTestStep : ISelfTestStep
{
    private const float MaxDifference = 0.01f;
    private const float SliderMaximum = 100;
    private const int SettleFrames = 60;

    private static readonly (MixerType Mixer, string Volume, string Mute)[] Settings =
    [
        (MixerType.Bgm, "SoundBgm", "IsSndBgm"),
        (MixerType.SoundEffects, "SoundSe", "IsSndSe"),
        (MixerType.Voice, "SoundVoice", "IsSndVoice"),
        (MixerType.System, "SoundSystem", "IsSndSystem"),
        (MixerType.Environment, "SoundEnv", "IsSndEnv"),
        (MixerType.Performance, "SoundPerform", "IsSndPerform"),
    ];

    private Phase phase;
    private int settledFrames;
    private float initialBgmVolume;

    private enum Phase
    {
        Compare,
        MoveSlider,
        MuteMaster,
        UnmuteMaster,
        Unfocus,
    }

    /// <inheritdoc/>
    public string Name => "Test Audio Volumes";

    /// <inheritdoc/>
    public SelfTestStepResult RunStep()
    {
        var audio = Service<AudioManager>.Get();
        var config = Service<GameConfig>.Get().System;

        if (audio.GetMixerVolume(MixerType.None) != 1)
            return SelfTestStepResult.Fail;

        return this.phase switch
        {
            Phase.Compare => this.RunCompare(audio, config),
            Phase.MoveSlider => this.RunMoveSlider(audio, config),
            Phase.MuteMaster => this.RunMuteMaster(audio, config),
            Phase.UnmuteMaster => this.RunUnmuteMaster(audio, config),
            Phase.Unfocus => this.RunUnfocus(audio, config),
            _ => throw new ArgumentOutOfRangeException(),
        };
    }

    /// <inheritdoc/>
    public void CleanUp()
    {
        this.phase = Phase.Compare;
        this.settledFrames = 0;
    }

    private static bool IsMasterAudible(GameConfigSection config) =>
        config.TryGetUInt("SoundMaster", out var volume) && volume > 0 &&
        config.TryGetUInt("IsSndMaster", out var isMuted) && isMuted == 0;

    private static bool MatchesSettings(AudioManager audio, GameConfigSection config)
    {
        var masterVolume = audio.GetMixerVolume(MixerType.Global);
        var isMatching = masterVolume is > 0 and <= 1;

        foreach (var (mixer, volumeName, muteName) in Settings)
        {
            if (!config.TryGetUInt(volumeName, out var slider) || !config.TryGetUInt(muteName, out var isMuted))
                return false;

            var expected = isMuted == 0 ? masterVolume * slider / SliderMaximum : 0;
            var actual = audio.GetMixerVolume(mixer);

            ImGui.Text($"{mixer}: expected {expected:F3}, got {actual:F3}");
            isMatching &= Math.Abs(expected - actual) <= MaxDifference;
        }

        return isMatching;
    }

    private static bool IsSilent(AudioManager audio)
    {
        var isSilent = audio.GetMixerVolume(MixerType.Global) == 0;

        foreach (var (mixer, _, _) in Settings)
            isSilent &= audio.GetMixerVolume(mixer) == 0;

        return isSilent;
    }

    private SelfTestStepResult RunCompare(AudioManager audio, GameConfigSection config)
    {
        if (!IsMasterAudible(config))
        {
            ImGui.Text("Unmute the master volume and set it above 0"u8);
            return SelfTestStepResult.Waiting;
        }

        if (MatchesSettings(audio, config))
        {
            this.initialBgmVolume = audio.GetMixerVolume(MixerType.Bgm);
            return this.Advance(Phase.MoveSlider);
        }

        return this.HasSettled() ? SelfTestStepResult.Fail : SelfTestStepResult.Waiting;
    }

    private SelfTestStepResult RunMoveSlider(AudioManager audio, GameConfigSection config)
    {
        ImGui.Text("Change the BGM volume"u8);

        var hasChanged = Math.Abs(audio.GetMixerVolume(MixerType.Bgm) - this.initialBgmVolume) > MaxDifference;
        return MatchesSettings(audio, config) && hasChanged
                   ? this.Advance(Phase.MuteMaster)
                   : SelfTestStepResult.Waiting;
    }

    private SelfTestStepResult RunMuteMaster(AudioManager audio, GameConfigSection config)
    {
        ImGui.Text("Mute the master volume"u8);

        if (IsMasterAudible(config))
            return SelfTestStepResult.Waiting;

        if (IsSilent(audio))
            return this.Advance(Phase.UnmuteMaster);

        return this.HasSettled() ? SelfTestStepResult.Fail : SelfTestStepResult.Waiting;
    }

    private SelfTestStepResult RunUnmuteMaster(AudioManager audio, GameConfigSection config)
    {
        ImGui.Text("Unmute the master volume"u8);

        return IsMasterAudible(config) && MatchesSettings(audio, config)
                   ? this.Advance(Phase.Unfocus)
                   : SelfTestStepResult.Waiting;
    }

    private SelfTestStepResult RunUnfocus(AudioManager audio, GameConfigSection config)
    {
        ImGui.Text("Switch to another application for a moment"u8);

        if (Util.ApplicationIsActivated())
        {
            this.settledFrames = 0;
            return SelfTestStepResult.Waiting;
        }

        if (!this.HasSettled())
            return SelfTestStepResult.Waiting;

        if (!config.TryGetUInt("IsSoundAlways", out var playsInBackground))
            return SelfTestStepResult.Fail;

        var isAudible = audio.GetMixerVolume(MixerType.Global) > 0;
        return isAudible == (playsInBackground != 0) ? SelfTestStepResult.Pass : SelfTestStepResult.Fail;
    }

    private bool HasSettled() => ++this.settledFrames > SettleFrames;

    private SelfTestStepResult Advance(Phase next)
    {
        this.phase = next;
        this.settledFrames = 0;
        return SelfTestStepResult.Waiting;
    }
}
