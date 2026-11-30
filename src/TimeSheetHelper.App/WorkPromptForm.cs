using TimeSheetHelper.App.Services;
using TimeSheetHelper.Core.Timesheets;

namespace TimeSheetHelper.App;

/// <summary>Texts of the "Sur quoi travaillez-vous ?" window (French).</summary>
public static class WorkPromptText
{
    public const string Caption = "Time Sheet Helper — Sur quoi travaillez-vous ?";
    public const string Save = "Enregistrer";
    public const string Later = "Plus tard";
    public const string NotToday = "Pas aujourd'hui";
    public const string Explanation = "Votre réponse sera ajoutée comme commentaire aux créneaux de cette période, pour vous aider à compléter la feuille de temps.";
    public const string SaveFailed = "La note n'a pas pu être enregistrée";

    public static string Question(DateTime localStart) => $"Sur quoi travaillez-vous depuis {localStart:HH:mm} ?";

    /// <summary>The competing activities, or null when there are none to show.</summary>
    public static string? Hints(IReadOnlyList<string> hints) =>
        hints.Count == 0 ? null : "Votre activité est partagée entre : " + string.Join(" · ", hints) + ".";
}

/// <summary>
/// Small always-on-top window shown near the notification area. It never takes the focus when it appears, so typing in
/// another application is not interrupted; the user clicks into it to answer.
/// </summary>
public sealed class WorkPromptForm : Form
{
    private const int WS_EX_TOPMOST = 0x00000008;

    private readonly TextBox _answer;

    /// <summary>Raised with the typed text on "Enregistrer".</summary>
    public event Action<string>? Saved;

    public event Action? Snoozed;

    public event Action? SkippedToday;

    private bool _answered;

    public WorkPromptForm(WorkPrompt prompt, TimeZoneInfo timeZone, Icon? icon)
    {
        Text = WorkPromptText.Caption;
        Icon = icon;
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(prompt.StartUtc, DateTimeKind.Utc), timeZone);
        layout.Controls.Add(new Label
        {
            Text = WorkPromptText.Question(local),
            AutoSize = true,
            Font = new Font(Font, FontStyle.Bold),
            Margin = new Padding(0, 0, 0, 6),
        });
        if (WorkPromptText.Hints(prompt.Hints) is { } hints)
            layout.Controls.Add(new Label { Text = hints, AutoSize = true, MaximumSize = new Size(440, 0), Margin = new Padding(0, 0, 0, 6) });

        _answer = new TextBox { Width = 440, MaxLength = WorkNote.TextMaxLength, Margin = new Padding(0, 0, 0, 6) };
        _answer.TextChanged += (_, _) => UpdateSave();
        layout.Controls.Add(_answer);
        layout.Controls.Add(new Label
        {
            Text = WorkPromptText.Explanation,
            AutoSize = true,
            MaximumSize = new Size(440, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 8),
        });

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        var save = new Button { Text = WorkPromptText.Save, AutoSize = true, Enabled = false, Name = "save" };
        var later = new Button { Text = WorkPromptText.Later, AutoSize = true };
        var notToday = new Button { Text = WorkPromptText.NotToday, AutoSize = true };
        save.Click += (_, _) => Answer(() => Saved?.Invoke(_answer.Text.Trim()));
        later.Click += (_, _) => Answer(() => Snoozed?.Invoke());
        notToday.Click += (_, _) => Answer(() => SkippedToday?.Invoke());
        buttons.Controls.AddRange([save, later, notToday]);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        AcceptButton = save;
        CancelButton = later;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            // Top-most without activation: setting TopMost after creation would steal the focus.
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var area = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(this);
        Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
    }

    // Closing with the title bar "×" (or Échap) is "Plus tard".
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_answered)
        {
            _answered = true;
            Snoozed?.Invoke();
        }
        base.OnFormClosing(e);
    }

    private void UpdateSave()
    {
        if (Controls.Find("save", searchAllChildren: true).FirstOrDefault() is Button save)
            save.Enabled = _answer.Text.Trim().Length > 0;
    }

    private void Answer(Action raise)
    {
        if (_answered)
            return;
        _answered = true;
        raise();
        Close();
    }
}
