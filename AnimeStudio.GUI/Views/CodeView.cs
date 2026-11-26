using System;
using AnimeStudio.GUI.Core;
using Avalonia.Controls;
using AvaloniaEdit;

namespace AnimeStudio.GUI.Views
{
    public sealed class CodeView : TextEditor
    {
        protected override Type StyleKeyOverride => typeof(TextEditor);

        public CodeView()
        {
            IsReadOnly = true;
            ShowLineNumbers = true;
            // the colors of the lines on screen are kept otherwise
            ResourcesChanged += (_, _) => TextArea.TextView.Redraw();
        }

        public void Show(string text, string language)
        {
            // the old text must not be colored as the new language
            SyntaxHighlighting = null;
            Text = text;
            SyntaxHighlighting = CodeLanguage.Find(language, text);
            ScrollToHome();
        }
    }
}
