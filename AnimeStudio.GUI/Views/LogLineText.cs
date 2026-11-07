using System;
using AnimeStudio.GUI.ViewModels;
using AnimeStudio.GUI.Core;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace AnimeStudio.GUI.Views
{
    public sealed class LogLineText : TextBlock
    {
        protected override Type StyleKeyOverride => typeof(TextBlock);

        protected override void OnDataContextChanged(EventArgs e)
        {
            base.OnDataContextChanged(e);
            Rebuild();
        }

        public LogLineText()
        {
            // a new theme can keep the same variant
            ActualThemeVariantChanged += (_, _) => Rebuild();
            ResourcesChanged += (_, _) => Rebuild();
        }

        private void Rebuild()
        {
            var inlines = Inlines ??= new InlineCollection();
            inlines.Clear();
            if (DataContext is not LogLine line)
                return;

            var (tag, tagBrush, textBrush) = line.Event switch
            {
                LoggerEvent.Error => ("ERROR", "AppLogErrorBrush", "AppLogErrorBrush"),
                LoggerEvent.Warning => ("WARN ", "AppLogWarningBrush", "AppLogWarningBrush"),
                LoggerEvent.Debug => ("DEBUG", "AppLogDebugBrush", "AppLogInfoBrush"),
                LoggerEvent.Verbose => ("TRACE", "AppLogVerboseBrush", "AppLogVerboseBrush"),
                _ => ("INFO ", "AppLogInfoTagBrush", "AppLogInfoBrush"),
            };
            inlines.Add(new Run(line.Time) { Foreground = Brush("AppLogTimeBrush") });
            inlines.Add(new Run("  "));
            inlines.Add(new Run(tag) { Foreground = Brush(tagBrush), FontWeight = FontWeight.SemiBold });
            inlines.Add(new Run("  "));

            var text = line.Summary;
            var baseBrush = Brush(textBrush);
            foreach (var token in line.Tokens)
            {
                var run = new Run(text.Substring(token.Start, token.Length)) { Foreground = token.Kind == LogTokenKind.Text ? baseBrush : Brush(KeyOf(token.Kind)) };
                if (token.Kind == LogTokenKind.Url)
                    run.TextDecorations = global::Avalonia.Media.TextDecorations.Underline;
                inlines.Add(run);
            }
        }

        private static string KeyOf(LogTokenKind kind) => kind switch
        {
            LogTokenKind.Path => "AppLogPathBrush",
            LogTokenKind.Url => "AppLogUrlBrush",
            LogTokenKind.Number => "AppLogNumberBrush",
            LogTokenKind.Quoted => "AppLogQuotedBrush",
            LogTokenKind.Type => "AppLogTypeBrush",
            LogTokenKind.Good => "AppLogGoodBrush",
            _ => "AppLogBadBrush",
        };

        private IBrush Brush(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : null;
    }
}
