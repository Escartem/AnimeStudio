using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;

namespace AnimeStudio.GUI.Controls
{
    // The links are part of the text, so they wrap and can be selected with it.
    public sealed class LinkTextBlock : SelectableTextBlock
    {
        private static readonly Cursor hand = new(StandardCursorType.Hand);

        private readonly List<(int Start, int Length, string Url)> links = new();
        private int length;
        private string pressed;

        public event Action<string> LinkClicked;

        protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

        public void Add(Run run, string url)
        {
            if (url != null)
                links.Add((length, run.Text.Length, url));
            length += run.Text.Length;
            Inlines.Add(run);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (LinkAt(e.GetPosition(this)) != null)
                Cursor = hand;
            else
                ClearValue(CursorProperty);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? LinkAt(e.GetPosition(this)) : null;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (pressed != null && SelectionStart == SelectionEnd && LinkAt(e.GetPosition(this)) == pressed)
                LinkClicked?.Invoke(pressed);
            pressed = null;
        }

        private string LinkAt(Point point)
        {
            point -= new Point(Padding.Left, Padding.Top);
            return links.FirstOrDefault(x => TextLayout.HitTestTextRange(x.Start, x.Length).Any(area => area.Contains(point))).Url;
        }
    }
}
