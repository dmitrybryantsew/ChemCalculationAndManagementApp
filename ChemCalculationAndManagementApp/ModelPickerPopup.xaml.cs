using CommunityToolkit.Maui.Views;
using ChemCalculationAndManagementApp.Services;
using System.Collections.ObjectModel;

namespace ChemCalculationAndManagementApp;

public partial class ModelPickerPopup : Popup
{
    private readonly List<ModelPickerItem> _allItems;
    public ObservableCollection<ModelPickerItem> FilteredItems { get; } = new();
    public AiModel? SelectedModel { get; private set; }

    public ModelPickerPopup(List<ModelPickerItem> items)
    {
        InitializeComponent();
        _allItems = items;
        BindingContext = this;
        
        // Initially show all
        foreach (var item in _allItems)
            FilteredItems.Add(item);
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        var query = e.NewTextValue?.ToLowerInvariant() ?? string.Empty;
        
        FilteredItems.Clear();
        
        if (string.IsNullOrWhiteSpace(query))
        {
            foreach (var item in _allItems)
                FilteredItems.Add(item);
            return;
        }

        // Filter: show headers only if they have matching children
        var currentHeaderIncluded = false;
        ModelPickerItem? pendingHeader = null;

        foreach (var item in _allItems)
        {
            if (item.IsHeader)
            {
                pendingHeader = item;
                currentHeaderIncluded = false;
                continue;
            }

            if (item.SearchableText.Contains(query))
            {
                if (!currentHeaderIncluded && pendingHeader != null)
                {
                    FilteredItems.Add(pendingHeader);
                    currentHeaderIncluded = true;
                }
                FilteredItems.Add(item);
            }
        }
    }

    private async void OnModelSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is ModelPickerItem selected && !selected.IsHeader)
        {
            SelectedModel = selected.Model;
            await CloseAsync();
        }
    }
}
