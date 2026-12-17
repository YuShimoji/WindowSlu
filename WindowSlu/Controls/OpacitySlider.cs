using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace WindowSlu.Controls;

// Binding refreshes must never be interpreted as commands. UI Automation does not focus
// the slider or capture the mouse, so distinguish its requests explicitly.
public sealed class OpacitySlider : Slider
{
    internal bool AutomationInput { get; private set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new OpacityPeer(this);

    private sealed class OpacityPeer(OpacitySlider slider) : SliderAutomationPeer(slider), IRangeValueProvider
    {
        void IRangeValueProvider.SetValue(double value)
        {
            if (!slider.IsEnabled) throw new ElementNotEnabledException();
            if (!double.IsFinite(value) || value < slider.Minimum || value > slider.Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            slider.AutomationInput = true;
            try { slider.SetCurrentValue(ValueProperty, Math.Round(value)); }
            finally
            {
                slider.AutomationInput = false;
                slider.GetBindingExpression(ValueProperty)?.UpdateTarget();
            }
        }
    }
}
