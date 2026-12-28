using System.Threading;

using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.Sound;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Reads the sound settings of the game.
/// </summary>
internal sealed unsafe class GameMixer
{
    private static readonly MixerType[] Mixers = Enum.GetValues<MixerType>();

    private readonly float[] volumes = new float[Mixers.Length];

    /// <summary>
    /// Updates all volumes.
    /// </summary>
    public void Update()
    {
        ThreadSafety.AssertMainThread();

        var manager = SoundManager.Instance();

        foreach (var mixer in Mixers)
            Volatile.Write(ref this.volumes[(int)mixer], ReadVolume(manager, mixer));
    }

    /// <summary>
    /// Gets the volume of a mixer.
    /// </summary>
    /// <param name="mixer">The mixer.</param>
    /// <returns>The volume, including master volume, mute and background playback settings.</returns>
    public float GetVolume(MixerType mixer)
    {
        if (!Enum.IsDefined(mixer))
            throw new ArgumentOutOfRangeException(nameof(mixer), mixer, null);

        return mixer == MixerType.None ? 1 : Volatile.Read(ref this.volumes[(int)mixer]);
    }

    private static float ReadVolume(SoundManager* manager, MixerType mixer)
    {
        if (mixer == MixerType.None)
            return 1;

        if (manager == null || manager->Disabled)
            return 0;

        var isMasterMuted = manager->IsSndMaster;
        if (isMasterMuted)
            return 0;

        var masterVolume = manager->MasterVolume * manager->ActiveVolume;
        if (mixer != MixerType.Global)
            return masterVolume * manager->GetEffectiveVolume(GetBus(mixer));

        var mutesWhenInactive = manager->MuteSoundsWhenWindowInactive;
        return manager->WindowInactive && mutesWhenInactive ? 0 : masterVolume;
    }

    private static SoundBus GetBus(MixerType mixer) => mixer switch
    {
        MixerType.Bgm => SoundBus.Music,
        MixerType.SoundEffects => SoundBus.SE,
        MixerType.Voice => SoundBus.Voice,
        MixerType.System => SoundBus.System,
        MixerType.Environment => SoundBus.BG,
        MixerType.Performance => SoundBus.Instruments,
        _ => throw new ArgumentOutOfRangeException(nameof(mixer), mixer, null),
    };
}
