using Microsoft.Maui.Controls;
using ChemCalculationAndManagementApp.ViewModels;
using ChemCalculationAndManagementApp.Models;

namespace ChemCalculationAndManagementApp.Converters
{
    /// <summary>
    /// Selects the appropriate message template based on message role.
    /// User messages get blue right-aligned bubbles.
    /// Assistant messages get gray left-aligned bubbles.
    /// System messages get yellow centered notices.
    /// </summary>
    public class MessageTemplateSelector : DataTemplateSelector
    {
        public DataTemplate? UserTemplate { get; set; }
        public DataTemplate? AssistantTemplate { get; set; }
        public DataTemplate? SystemTemplate { get; set; }

        protected override DataTemplate? OnSelectTemplate(object item, BindableObject container)
        {
            if (item is MessageViewModel messageVm)
            {
                var selected = messageVm.Role switch
                {
                    MessageRole.User => UserTemplate,
                    MessageRole.Assistant => AssistantTemplate,
                    MessageRole.System => SystemTemplate,
                    _ => AssistantTemplate
                };

                if (selected != null)
                {
                    return selected;
                }
            }

            System.Diagnostics.Debug.WriteLine("[MessageTemplateSelector] WARNING: Missing template or item null. Falling back to default template.");
            return new DataTemplate(() =>
            {
                return new Label
                {
                    Text = "(message template unavailable)",
                    TextColor = Colors.Red,
                    Margin = new Thickness(10, 5)
                };
            });
        }
    }
}
