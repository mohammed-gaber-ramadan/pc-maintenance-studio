using System.Windows;
using System.Windows.Controls;
using PcMaintenanceStudio.Ui;

namespace PcMaintenanceStudio.Views;

public partial class HelpView : UserControl
{
    public HelpView()
    {
        InitializeComponent();
        UiText.Translate(this);
        Topics.ItemsSource = HelpContent.Topics;
        Topics.SelectedIndex = 0;
    }

    public void Show(string topicId)
    {
        var topic = HelpContent.Topics.FirstOrDefault(t => t.Id == topicId);
        if (topic != null) Topics.SelectedItem = topic;
    }

    private void Topics_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Topics.SelectedItem is not HelpTopic topic) return;
        Body.Children.Clear();
        Body.Children.Add(new TextBlock { Text = topic.Title, Style = (Style)FindResource("SectionTitle"), FontSize = 22, Margin = new Thickness(0, 0, 0, 8) });
        foreach (var block in topic.Blocks)
        {
            switch (block.Kind)
            {
                case HelpBlockKind.Heading:
                    Body.Children.Add(new TextBlock { Text = block.Text, Style = (Style)FindResource("HelpHeading") });
                    break;
                case HelpBlockKind.Paragraph:
                    Body.Children.Add(new TextBlock { Text = block.Text, Style = (Style)FindResource("HelpBody") });
                    break;
                default:
                    var row = new DockPanel { Margin = new Thickness(4, 0, 0, 6) };
                    var dot = new TextBlock { Text = "•", Style = (Style)FindResource("HelpBody"), Margin = new Thickness(0, 0, 10, 0) };
                    DockPanel.SetDock(dot, Dock.Left);
                    row.Children.Add(dot);
                    row.Children.Add(new TextBlock { Text = block.Text, Style = (Style)FindResource("HelpBody"), Margin = new Thickness(0) });
                    Body.Children.Add(row);
                    break;
            }
        }
        ContentScroller.ScrollToTop();
    }
}
