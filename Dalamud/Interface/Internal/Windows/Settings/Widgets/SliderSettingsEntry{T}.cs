using System.Diagnostics.CodeAnalysis;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Interface.Colors;
using Dalamud.Utility.Internal;

namespace Dalamud.Interface.Internal.Windows.Settings.Widgets
{
    [SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1600:Elements should be documented", Justification = "Internals")]
    internal sealed class SliderSettingsEntry<T> : SettingsEntry where T : struct, Enum
    {
        private readonly Action<T>? change;

        private readonly LoadSettingDelegate load;
        private readonly SaveSettingDelegate save;

        private readonly T fallbackValue;

        private T valueBacking;

        private int selectedOption;

        public SliderSettingsEntry(
            LazyLoc name,
            LazyLoc description,
            LoadSettingDelegate load,
            SaveSettingDelegate save,
            Action<T>? change = null,
            T fallbackValue = default)
        {
            this.Name = name;
            this.Description = description;
            this.load = load;
            this.save = save;
            this.change = change;
            this.fallbackValue = fallbackValue;
        }

        public delegate T LoadSettingDelegate(DalamudConfiguration config);

        public delegate void SaveSettingDelegate(T value, DalamudConfiguration config);

        public Func<T, string> FriendlyEnumNameGetter { get; init; } = x => x.ToString();

        public Func<T, string> FriendlyEnumDescriptionGetter { get; init; } = _ => string.Empty;

        public T Value
        {
            get => this.valueBacking;
            set
            {
                if (Equals(value, this.valueBacking))
                    return;
                this.valueBacking = value;
                this.change?.Invoke(value);
            }
        }

        public LazyLoc Description { get; set; }

        public override void Draw()
        {
            var name = this.Name.ToString();
            var description = this.Description.ToString();

            ImGui.TextWrapped(name);
            ImGui.TextColored(ImGuiColors.DalamudGrey, description);
            var idx = this.valueBacking;
            var values = Enum.GetValues<T>();

            if (!values.Contains(idx))
            {
                idx = Enum.IsDefined(this.fallbackValue)
                          ? this.fallbackValue
                          : throw new InvalidOperationException("No fallback value for enum");
                this.valueBacking = idx;
            }

            var friendlyName = this.FriendlyEnumNameGetter(this.valueBacking);

            if (ImGui.SliderInt($"##{name}_slider", ref this.selectedOption, 0, values.Length - 1, friendlyName, ImGuiSliderFlags.NoInput))
            {
                this.Value = Enum.Parse<T>(this.selectedOption.ToString());
                this.Save();
            }

            ImGui.TextColored(ImGuiColors.DalamudGrey2, this.FriendlyEnumDescriptionGetter(this.Value));
        }

        public override void Load()
        {
            this.valueBacking = this.load(Service<DalamudConfiguration>.Get());
            this.IsValid = true;
        }

        public override void Save() => this.save(this.Value, Service<DalamudConfiguration>.Get());
    }
}
