using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Dalamud.Audio;
using Dalamud.Audio.Internal;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

using Serilog;

namespace Dalamud.Interface.Internal.Windows.Data.Widgets;

/// <summary>
/// Widget for testing audio playback.
/// </summary>
internal class AudioWidget : IDataWindowWidget, IDisposable
{
    // TODO expose "list of supported formats" for pickers?
    private const string AudioFilters = "Audio{.wav,.mp3,.flac,.m4a,.aac,.wma,.ogg},.*";
    private const float InputWidth = 200;

    private static readonly MixerType[] Mixers = Enum.GetValues<MixerType>();

    private readonly FileDialogManager fileDialogManager = new();
    private readonly List<IAudioClip> clips = [];

    private AudioSession? session;
    private Task<IAudioClip>? loadTask;

    private string path = string.Empty;

    private MixerType mixer = MixerType.System;
    private float volume = 1;
    private float fadeInSeconds;
    private float fadeOutSeconds;
    private bool isLooping;
    private bool isEndless = true;
    private int loopStart;
    private int loopEnd;
    private int loopRepeats = 1;

    /// <inheritdoc/>
    public string[]? CommandShortcuts { get; init; } = ["audio"];

    /// <inheritdoc/>
    public string DisplayName { get; init; } = "Audio";

    /// <inheritdoc/>
    public bool Ready { get; set; }

    /// <inheritdoc/>
    public void Load()
    {
        this.session ??= new(Service<AudioManager>.Get(), null, "Dalamud");
        this.Ready = true;
    }

    /// <inheritdoc/>
    public void Dispose() => this.session?.Dispose();

    /// <inheritdoc/>
    public void Draw()
    {
        if (this.session == null)
            return;

        this.CompleteLoad();

        this.DrawOptions();
        ImGuiHelpers.ScaledDummy(5);

        using (var tabBar = ImRaii.TabBar("###audioTabs"u8))
        {
            if (tabBar)
            {
                DrawTab("Clips", () => this.DrawClips(this.session));
                DrawTab("Instances", this.DrawInstances);
                DrawTab("Mixers", () => DrawMixers(this.session));
            }
        }

        this.fileDialogManager.Draw();
    }

    private static void DrawTab(string name, Action draw)
    {
        using var tab = ImRaii.TabItem(name);
        if (tab)
            draw();
    }

    private static void DrawEnum<T>(string label, T[] values, ref T value)
        where T : struct, Enum
    {
        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);

        using var combo = ImRaii.Combo(label, value.ToString());
        if (!combo)
            return;

        foreach (var option in values)
        {
            if (ImGui.Selectable(option.ToString(), option.Equals(value)))
                value = option;
        }
    }

    private static void DrawMixers(AudioSession session)
    {
        using var table = ImRaii.Table("###audioMixers"u8, 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit);
        if (!table)
            return;

        foreach (var type in Mixers)
        {
            ImGui.TableNextColumn();
            ImGui.Text(type.ToString());

            ImGui.TableNextColumn();
            ImGui.Text($"{session.GetMixerVolume(type):F4}");
        }
    }

    private static string GetState(AudioInstance instance)
    {
        if (!instance.IsPlaying)
            return "Ended";

        return instance.IsPaused ? "Paused" : "Playing";
    }

    private void DrawOptions()
    {
        DrawEnum("Mixer", Mixers, ref this.mixer);

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.SliderFloat("Volume"u8, ref this.volume, 0, 2);

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.SliderFloat("Fade in (s)"u8, ref this.fadeInSeconds, 0, 10);

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.SliderFloat("Fade out (s)"u8, ref this.fadeOutSeconds, 0, 10);

        ImGui.Checkbox("Loop"u8, ref this.isLooping);
        if (!this.isLooping)
            return;

        using var indent = ImRaii.PushIndent();

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.InputInt("Start frame"u8, ref this.loopStart);

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.InputInt("End frame"u8, ref this.loopEnd);

        ImGui.Checkbox("Endless"u8, ref this.isEndless);
        if (this.isEndless)
            return;

        ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
        ImGui.InputInt("Repeats"u8, ref this.loopRepeats);
    }

    private void DrawClips(AudioSession owner)
    {
        ImGui.InputText("Path"u8, ref this.path, 1024);
        ImGui.SameLine();
        if (ImGui.Button("Browse"u8))
            this.fileDialogManager.OpenFileDialog("Select audio", AudioFilters, this.OnFileSelected);

        using (ImRaii.Disabled(this.loadTask != null))
        {
            if (ImGui.Button("Load to memory"u8))
                this.StartLoad(() => owner.CreateFromFileAsync(this.path));

            ImGui.SameLine();
            if (ImGui.Button("Load streamed"u8))
                this.StartLoad(() => owner.CreateFromFileAsync(this.path, AudioLoadMode.Streamed));

            ImGui.SameLine();
            if (ImGui.Button("Load from stream"u8))
                this.StartLoad(() => owner.CreateFromStreamAsync(File.OpenRead(this.path)));
        }

        ImGui.Separator();

        foreach (var clip in this.clips.ToArray())
        {
            using var id = ImRaii.PushId(clip.GetHashCode());

            if (ImGui.Button("Play"u8))
                this.Run(() => this.Track(clip.Play(this.CreateOptions())));

            ImGui.SameLine();
            if (ImGui.Button("Dispose"u8))
            {
                clip.Dispose();
                this.clips.Remove(clip);
            }

            ImGui.SameLine();
            ImGui.Text($"{(clip as AudioClip)?.Name}: {clip.Duration:mm\\:ss\\.fff}, {clip.SampleRate} Hz, {clip.FrameCount} frames");
        }
    }

    private void DrawInstances()
    {
        using var table = ImRaii.Table("###audioInstances"u8, 7, ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders | ImGuiTableFlags.SizingFixedFit);
        if (!table)
            return;

        ImGui.TableSetupColumn("Owner"u8);
        ImGui.TableSetupColumn("Source"u8);
        ImGui.TableSetupColumn("Mixer"u8);
        ImGui.TableSetupColumn("Position"u8);
        ImGui.TableSetupColumn("State"u8);
        ImGui.TableSetupColumn("Volume"u8);
        ImGui.TableSetupColumn("Actions"u8);
        ImGui.TableHeadersRow();

        foreach (var instance in Service<AudioManager>.Get().GetInstances())
        {
            using var id = ImRaii.PushId(instance.GetHashCode());

            ImGui.TableNextColumn();
            ImGui.Text(instance.Origin.OwnerName);

            ImGui.TableNextColumn();
            ImGui.Text(instance.Origin.SourceName);

            ImGui.TableNextColumn();
            ImGui.Text(instance.Mixer.ToString());

            ImGui.TableNextColumn();
            ImGui.Text($"{instance.Position:mm\\:ss\\.fff}");

            ImGui.TableNextColumn();
            ImGui.Text(GetState(instance));

            ImGui.TableNextColumn();
            var instanceVolume = instance.Volume;
            ImGui.SetNextItemWidth(InputWidth * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat("###volume"u8, ref instanceVolume, 0, 2, "%.2f"u8, ImGuiSliderFlags.AlwaysClamp))
                instance.Volume = instanceVolume;

            ImGui.TableNextColumn();
            this.DrawActions(instance);
        }
    }

    private void DrawActions(AudioInstance instance)
    {
        if (ImGui.Button(instance.IsPaused ? "Resume" : "Pause"))
        {
            if (instance.IsPaused)
                instance.Resume();
            else
                instance.Pause();
        }

        ImGui.SameLine();
        if (ImGui.Button("Exit loop"u8))
            instance.ExitLoop();

        ImGui.SameLine();
        if (ImGui.Button("Stop"u8))
            instance.Stop(TimeSpan.FromSeconds(this.fadeOutSeconds));
    }

    private AudioPlayOptions CreateOptions() => new()
    {
        Mixer = this.mixer,
        Volume = this.volume,
        FadeIn = TimeSpan.FromSeconds(this.fadeInSeconds),
        Loop = this.isLooping
                   ? new(this.loopStart, this.loopEnd == 0 ? null : this.loopEnd, this.isEndless ? null : this.loopRepeats)
                   : null,
    };

    private void OnFileSelected(bool isConfirmed, string selectedPath)
    {
        if (isConfirmed)
            this.path = selectedPath;
    }

    private void StartLoad(Func<Task<IAudioClip>> load) => this.Run(() => this.loadTask = load());

    private void CompleteLoad()
    {
        if (this.loadTask is not { IsCompleted: true } task)
            return;

        this.loadTask = null;
        this.Run(() => this.clips.Add(task.GetAwaiter().GetResult()));
    }

    private void Track(IAudioInstance instance)
    {
        Log.Information("Audio instance started");
        instance.Completed += x => Log.Information(@"Audio instance completed at {Position:mm\\:ss\\.fff}", x.Position);
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error during audio processing");
        }
    }
}
