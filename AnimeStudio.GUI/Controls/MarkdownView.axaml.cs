using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using AnimeStudio.GUI.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;

namespace AnimeStudio.GUI.Controls
{
    public partial class MarkdownView : UserControl
    {
        public static readonly StyledProperty<string> TextProperty =
            AvaloniaProperty.Register<MarkdownView, string>(nameof(Text));

        public static readonly StyledProperty<ICommand> LinkCommandProperty =
            AvaloniaProperty.Register<MarkdownView, ICommand>(nameof(LinkCommand));

        static MarkdownView()
        {
            TextProperty.Changed.AddClassHandler<MarkdownView>((view, _) => view.Content = view.Blocks(Markdown.Parse(view.Text), 8));
        }

        public MarkdownView()
        {
            InitializeComponent();
        }

        public string Text
        {
            get => GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        public ICommand LinkCommand
        {
            get => GetValue(LinkCommandProperty);
            set => SetValue(LinkCommandProperty, value);
        }

        private StackPanel Blocks(IEnumerable<MarkdownBlock> blocks, double spacing)
        {
            var panel = new StackPanel { Spacing = spacing };
            panel.Children.AddRange(blocks.Select(Block));
            return panel;
        }

        private Control Block(MarkdownBlock block) => block switch
        {
            MarkdownText { Level: 0 } text => Line(text.Spans),
            MarkdownText text => Line(text.Spans, $"h{Math.Min(text.Level, 4)}"),
            MarkdownCode code => new Border { Classes = { "code" }, Child = new SelectableTextBlock { Text = code.Text } },
            MarkdownQuote quote => new Border { Classes = { "quote" }, Child = Blocks(quote.Blocks, 8) },
            MarkdownList list => List(list),
            MarkdownTable table => Table(table),
            _ => new Border { Classes = { "rule" } },
        };

        private LinkTextBlock Line(IEnumerable<MarkdownSpan> spans, string style = null)
        {
            var line = new LinkTextBlock();
            if (style != null)
                line.Classes.Add(style);
            line.LinkClicked += url => LinkCommand?.Execute(url);
            foreach (var span in spans)
            {
                var run = new Run(span.Text);
                run.Classes.Set("bold", span.Bold);
                run.Classes.Set("italic", span.Italic);
                run.Classes.Set("code", span.Code);
                run.Classes.Set("link", span.Url != null);
                line.Add(run, span.Url);
            }
            return line;
        }

        private Grid List(MarkdownList list)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowSpacing = 4 };
            foreach (var (row, item) in list.Items.Index())
            {
                Place(grid, new TextBlock { Classes = { "marker" }, Text = item.Marker }, row, 0);
                Place(grid, Blocks(item.Blocks, 4), row, 1);
            }
            return grid;
        }

        private Grid Table(MarkdownTable table)
        {
            var grid = new Grid();
            for (var column = 0; column < table.Rows.Max(x => x.Count); column++)
            {
                var length = table.Rows.Max(x => column < x.Count ? x[column].Sum(span => span.Text.Length) : 0);
                grid.ColumnDefinitions.Add(new ColumnDefinition(Math.Min(length, 54) + 6, GridUnitType.Star));
            }
            foreach (var (row, cells) in table.Rows.Index())
            {
                for (var column = 0; column < grid.ColumnDefinitions.Count; column++)
                {
                    var cell = new Border { Classes = { "cell" }, Child = Line(column < cells.Count ? cells[column] : []) };
                    cell.Classes.Set("header", row == 0);
                    Place(grid, cell, row, column);
                }
            }
            return grid;
        }

        private static void Place(Grid grid, Control control, int row, int column)
        {
            if (grid.RowDefinitions.Count <= row)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }
    }
}
