using ChemCalculationAndManagementApp.Models;
using ChemCalculationAndManagementApp.ViewModels;
using CommunityToolkit.Maui.Views;

namespace ChemCalculationAndManagementApp;

public partial class RecordEditorPopup : Popup
{
    private readonly PersonalOrganizerViewModel _viewModel;

    public enum EditorKind { Record, Issue }

    public EditorKind Kind { get; }
    public PersonalOrganizerRecord? Record { get; private set; }
    public IssueRecord? Issue { get; private set; }
    public enum PopupResult { Saved, Deleted, Cancelled }
    public PopupResult Result { get; private set; } = PopupResult.Cancelled;

    public RecordEditorPopup(PersonalOrganizerViewModel viewModel, PersonalOrganizerRecord record)
    {
        InitializeComponent();
        _viewModel = viewModel;
        Kind = EditorKind.Record;
        Record = record;
        BindingContext = _viewModel;
        HeaderLabel.Text = record.Id == 0 ? "New Record" : "Edit Record";
        BuildRecordEditor(record);
    }

    public RecordEditorPopup(PersonalOrganizerViewModel viewModel, IssueRecord issue)
    {
        InitializeComponent();
        _viewModel = viewModel;
        Kind = EditorKind.Issue;
        Issue = issue;
        BindingContext = _viewModel;
        HeaderLabel.Text = issue.Id == 0 ? "New Issue" : "Edit Issue";
        BuildIssueEditor(issue);
    }

    private void BuildRecordEditor(PersonalOrganizerRecord record)
    {
        EditorHost.Add(MakeEntry("Title", record, nameof(record.Title)));
        EditorHost.Add(MakeRow(
            MakePicker("Kind", _viewModel.EditableKinds, record, nameof(record.Kind)),
            MakePicker("Area", _viewModel.EditableAreas, record, nameof(record.Area)),
            MakePicker("Status", _viewModel.StatusOptions, record, nameof(record.Status))));
        EditorHost.Add(MakeEntry("Priority", record, nameof(record.Priority)));
        EditorHost.Add(MakeEntry("Tags", record, nameof(record.TagsCsv)));
        EditorHost.Add(MakeEntry("Url", record, nameof(record.Url)));
        EditorHost.Add(MakeEntry("Repository", record, nameof(record.RepositoryUrl)));
        EditorHost.Add(MakeEntry("Local Path", record, nameof(record.LocalPath)));
        EditorHost.Add(MakeEditor("Next Action", record, nameof(record.NextAction), 70));
        EditorHost.Add(MakeEditor("Description", record, nameof(record.Description), 80));
        EditorHost.Add(MakeEditor("Notes", record, nameof(record.Notes), 120));
        EditorHost.Add(MakeEntry("Review Reason", record, nameof(record.ReviewReason)));
        EditorHost.Add(MakeReadOnly("RawText", record, nameof(record.RawText)));
    }

    private void BuildIssueEditor(IssueRecord issue)
    {
        EditorHost.Add(MakeEntry("Title", issue, nameof(issue.Title)));
        EditorHost.Add(MakeRow(
            MakePicker("Status", _viewModel.IssueStatusOptions, issue, nameof(issue.Status)),
            MakePicker("Priority", _viewModel.IssuePriorityOptions, issue, nameof(issue.Priority)),
            new VerticalStackLayout()));
        EditorHost.Add(MakeEntry("Labels (comma separated)", issue, nameof(issue.LabelsCsv)));
        EditorHost.Add(MakeEditor("Body", issue, nameof(issue.Body), 160));

        if (issue.IsPushedToGitHub)
        {
            EditorHost.Add(MakeReadOnly("GitHub Url", issue, nameof(issue.GitHubIssueUrl)));
        }
    }

    private static VerticalStackLayout MakeEntry(string label, object source, string propertyName)
    {
        var stack = new VerticalStackLayout { Spacing = 4 };
        stack.Add(new Label { Text = label, FontSize = 12, TextColor = Color.FromArgb("#57606A") });
        var entry = new Entry();
        entry.SetBinding(Entry.TextProperty, new Binding(propertyName, BindingMode.TwoWay, source: source));
        stack.Add(entry);
        return stack;
    }

    private static VerticalStackLayout MakeEditor(string label, object source, string propertyName, int minHeight)
    {
        var stack = new VerticalStackLayout { Spacing = 4 };
        stack.Add(new Label { Text = label, FontSize = 12, TextColor = Color.FromArgb("#57606A") });
        var editor = new Editor { AutoSize = EditorAutoSizeOption.TextChanges, MinimumHeightRequest = minHeight };
        editor.SetBinding(Editor.TextProperty, new Binding(propertyName, BindingMode.TwoWay, source: source));
        stack.Add(editor);
        return stack;
    }

    private static VerticalStackLayout MakePicker(string label, IEnumerable<string> items, object source, string propertyName)
    {
        var stack = new VerticalStackLayout { Spacing = 4 };
        stack.Add(new Label { Text = label, FontSize = 12, TextColor = Color.FromArgb("#57606A") });
        var picker = new Picker { ItemsSource = items.ToList() };
        picker.SetBinding(Picker.SelectedItemProperty, new Binding(propertyName, BindingMode.TwoWay, source: source));
        stack.Add(picker);
        return stack;
    }

    private static VerticalStackLayout MakeReadOnly(string label, object source, string propertyName)
    {
        var stack = new VerticalStackLayout { Spacing = 4 };
        stack.Add(new Label { Text = label, FontSize = 12, TextColor = Color.FromArgb("#57606A") });
        var lbl = new Label { FontSize = 12, TextColor = Color.FromArgb("#57606A"), LineBreakMode = LineBreakMode.WordWrap };
        lbl.SetBinding(Label.TextProperty, new Binding(propertyName, source: source));
        stack.Add(lbl);
        return stack;
    }

    private static Grid MakeRow(params View[] columns)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        var defs = new ColumnDefinitionCollection();
        for (var i = 0; i < columns.Length; i++)
        {
            defs.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(columns[i], i);
            grid.Add(columns[i]);
        }
        grid.ColumnDefinitions = defs;
        return grid;
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        Result = PopupResult.Saved;
        await CloseAsync(Result);
    }

    private async void OnDeleteClicked(object? sender, EventArgs e)
    {
        Result = PopupResult.Deleted;
        await CloseAsync(Result);
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        Result = PopupResult.Cancelled;
        await CloseAsync(Result);
    }
}
