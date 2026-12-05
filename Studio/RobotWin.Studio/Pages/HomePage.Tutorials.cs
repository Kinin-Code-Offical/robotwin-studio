using System;
using System.Windows;
using System.Windows.Controls;
using RobotWin.Studio.Shell;

namespace RobotWin.Studio.Pages
{
    /// <summary>
    /// [egitim-projeleri] The tutorials on the start page, above the templates: the learning path's five levels, then a
    /// tutorial for each work area and each kind of physics; a card starts its guide.
    /// </summary>
    public partial class HomePage
    {
        private void BuildTutorials()
        {
            TutorialList.Children.Clear();
            for (int level = 1; level <= MainWindow.LearningLevelNames.Length; level++)
            {
                int n = level;
                TutorialCard(Lang.T("Öğrenme yolu") + " · " + n, Lang.T(MainWindow.LearningLevelNames[n - 1]), () => _shell.StartLearningGuide(n));
            }

            foreach (var t in MainWindow.Tutorials)
            {
                string id = t.Id;
                TutorialCard(Lang.T(t.Area), Lang.T(t.Title), () => _shell.StartTutorial(id), Lang.T(t.Line));
            }
        }

        private FrameworkElement TutorialCard(string kind, string title, Action start, string? line = null)
        {
            var text = new StackPanel { Width = 196 };
            var head = new TextBlock { Text = kind, TextTrimming = TextTrimming.CharacterEllipsis };
            head.SetResourceReference(StyleProperty, "Text.Overline");
            text.Children.Add(head);
            var name = new TextBlock { Text = title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "B.Text");
            text.Children.Add(name);
            if (line != null)
            {
                var what = new TextBlock { Text = line, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = line };
                what.SetResourceReference(StyleProperty, "Text.Caption");
                text.Children.Add(what);
            }

            var card = new Button { Content = text, Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(-6, 0, 10, 8), HorizontalContentAlignment = HorizontalAlignment.Left };
            card.SetResourceReference(StyleProperty, "Btn.Ghost");
            card.Click += (_, _) => start();
            TutorialList.Children.Add(card);
            return card;
        }
    }
}
