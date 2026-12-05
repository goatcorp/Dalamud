using System.Diagnostics.CodeAnalysis;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility.Internal;

namespace Dalamud.Interface.Internal.Windows.Settings.Widgets
{
    [SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1600:Elements should be documented", Justification = "Internals")]
    internal sealed class RadioButtonSettingsEntry<T> : SettingsEntry where T : struct, Enum
    {
        private readonly Action<T>? change;

        private readonly LoadSettingDelegate load;
        private readonly SaveSettingDelegate save;

        private readonly T fallbackValue;

        private T valueBacking;

        private int selectedOption;

        private bool useTableFormat;

        public RadioButtonSettingsEntry(
            LazyLoc name,
            LazyLoc description,
            LoadSettingDelegate load,
            SaveSettingDelegate save,
            Action<T>? change = null,
            T fallbackValue = default,
            bool useTableFormat = false)
        {
            this.Name = name;
            this.Description = description;
            this.load = load;
            this.save = save;
            this.change = change;
            this.fallbackValue = fallbackValue;
            this.useTableFormat = useTableFormat;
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

            var i = 0;

            if (this.useTableFormat)
            {
                var tableName = $"##SettingWindow_{this.Name}";
                using (_ = ImRaii.Table(tableName, 2, ImGuiTableFlags.None))
                {
                    ImGui.TableSetupColumn("selection", ImGuiTableColumnFlags.NoHeaderLabel | ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.NoSort, 80.0f * ImGuiHelpers.GlobalScale);
                    ImGui.TableSetupColumn("description", ImGuiTableColumnFlags.NoHeaderLabel | ImGuiTableColumnFlags.WidthStretch);
                    foreach (var value in values)
                    {
                        ImGui.TableNextRow();
                        using (_ = ImRaii.PushId(i))
                        {
                            ImGui.TableSetColumnIndex(0);
                            if (ImGui.RadioButton(this.FriendlyEnumNameGetter(value), ref this.selectedOption, i))
                            {
                                this.Value = value;
                                this.Save();
                            }

                            ImGui.TableSetColumnIndex(1);
                            ImGui.TextWrapped(this.FriendlyEnumDescriptionGetter(value));
                        }
                            
                        i++;
                    }
                }
            }
            else
            {
                foreach (var value in values)
                {
                    if (ImGui.RadioButton(this.FriendlyEnumDescriptionGetter(value), ref this.selectedOption, i))
                    {
                        this.Value = value;
                        this.Save();
                    }

                    i++;
                }
            }
        }

        public override void Load()
        {
            this.valueBacking = this.load(Service<DalamudConfiguration>.Get());
            this.IsValid = true;
        }

        public override void Save() => this.save(this.Value, Service<DalamudConfiguration>.Get());
    }
}
