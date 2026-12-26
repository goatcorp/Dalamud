using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Audio;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Serilog;
#pragma warning disable Dalamud001

namespace Dalamud.CorePlugin
{
    /// <summary>
    /// Class responsible for drawing the main plugin window.
    /// </summary>
    internal class PluginWindow : Window, IDisposable
    {
        private const string BgmResource = "thank_you_for_the_plugins.mp3";
        private const string SfxResource = "weird_birds.wav";

        private readonly IAudioProvider audio;
        private readonly Lock sync = new();
        private readonly List<IAudioInstance> instances = [];

        private Task<IAudioClip>? bgmClip;
        private Task<IAudioClip>? sfxClip;
        private bool isBgmLooping;

        /// <summary>
        /// Initializes a new instance of the <see cref="PluginWindow"/> class.
        /// </summary>
        /// <param name="audio">Audio service.</param>
        public PluginWindow(IAudioProvider audio)
            : base("CorePlugin")
        {
            this.audio = audio;
            this.IsOpen = true;

            this.Size = new Vector2(810, 520);
            this.SizeCondition = ImGuiCond.FirstUseEver;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
        }

        /// <inheritdoc/>
        public override void OnOpen()
        {
        }

        /// <inheritdoc/>
        public override void Draw()
        {
            if (ImGui.Button("Play BGM (system mixer)"))
            {
                this.bgmClip ??= this.audio.CreateFromStreamAsync(OpenResource(BgmResource));
                _ = this.PlayAsync(this.bgmClip, MixerType.System, this.isBgmLooping ? new AudioLoop()
                {
                    StartFrame = 2338669,
                    EndFrame = 4060422,
                }
                : null);
            }

            ImGui.SameLine();
            ImGui.Checkbox("Loop", ref this.isBgmLooping);

            ImGui.SameLine();
            if (ImGui.Button("Transition out"))
                this.ExitLoops();

            if (ImGui.Button("Play SFX one shot (sfx mixer)"))
            {
                this.sfxClip ??= this.audio.CreateFromStreamAsync(OpenResource(SfxResource));
                _ = this.PlayAsync(this.sfxClip, MixerType.SoundEffects);
            }

            if (ImGui.Button("Stop all"))
                this.StopAll();
        }

        private static Stream OpenResource(string name) =>
            typeof(PluginWindow).Assembly.GetManifestResourceStream(typeof(PluginWindow), name)
            ?? throw new Exception();

        private async Task PlayAsync(Task<IAudioClip> clipTask, MixerType mixer, AudioLoop? loop = null)
        {
            try
            {
                var clip = await clipTask;
                var instance = clip.Play(new() { Mixer = mixer, Loop = loop });

                lock (this.sync)
                {
                    this.instances.RemoveAll(x => !x.IsPlaying);
                    this.instances.Add(instance);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Could not play audio");
            }
        }

        private void ExitLoops()
        {
            lock (this.sync)
            {
                foreach (var instance in this.instances)
                    instance.ExitLoop();
            }
        }

        private void StopAll()
        {
            lock (this.sync)
            {
                foreach (var instance in this.instances)
                    instance.Stop();

                this.instances.Clear();
            }
        }
    }
}
