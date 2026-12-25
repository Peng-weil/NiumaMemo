using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LightNote
{
    public sealed class MarkdownEditor : RichTextBox
    {
        sealed class Snapshot { public string Text; public int Caret; }
        readonly Stack<Snapshot> undo = new Stack<Snapshot>(), redo = new Stack<Snapshot>();
        readonly DispatcherTimer formatTimer;
        readonly DispatcherTimer tabTimer;
        readonly DoubleTabGesture doubleTab = new DoubleTabGesture();
        string source = "";
        bool changing, formatting, composing, ready;
        DateTime lastInput;
        int lastCaret;
        Palette palette = Palette.All[0];
        double size = 16;
        string family = "Microsoft YaHei UI";
        bool bold;
        MarkdownAdorner adornment;
        public List<MdLine> Lines = new List<MdLine>();
        public event EventHandler SourceChanged;
        public event EventHandler TemplatesRequested;
        public string Markdown { get { return source; } }

        public MarkdownEditor()
        {
            Background = Brushes.Transparent; BorderThickness = new Thickness(0); Padding = new Thickness(0);
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto; HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            IsDocumentEnabled = false; IsUndoEnabled = false; AcceptsTab = true; FocusVisualStyle = null;
            SelectionBrush = Ui.Brush("#A8BFA2"); SelectionOpacity = 0.45;
            AutomationProperties.SetName(this, "便签内容");
            SpellCheck.SetIsEnabled(this, false);
            formatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            tabTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            tabTimer.Tick += delegate { tabTimer.Stop(); doubleTab.Reset(); if (IsKeyboardFocusWithin && !composing) ReplaceSelection("\t"); };
            formatTimer.Tick += delegate { formatTimer.Stop(); if (!composing) RefreshFormatting(); };
            Loaded += delegate
            {
                AttachAdorner(); RefreshFormatting();
            };
            Unloaded += delegate { formatTimer.Stop(); tabTimer.Stop(); doubleTab.Reset(); };
            SelectionChanged += delegate { if (!formatting && !changing) { lastCaret = Offset(CaretPosition); QueueFormat(); } };
            GotKeyboardFocus += delegate { QueueFormat(); }; LostKeyboardFocus += delegate { tabTimer.Stop(); doubleTab.Reset(); QueueFormat(); };
            AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(delegate { if (adornment != null) adornment.InvalidateVisual(); }));
            SizeChanged += delegate { if (adornment != null) adornment.InvalidateVisual(); };
            TextCompositionManager.AddPreviewTextInputStartHandler(this, delegate { composing = true; formatTimer.Stop(); });
            TextCompositionManager.AddPreviewTextInputHandler(this, delegate { composing = false; QueueFormat(); });
            DataObject.AddPastingHandler(this, delegate(object sender, DataObjectPastingEventArgs e)
            {
                string text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (text == null) text = e.DataObject.GetData(DataFormats.Text) as string;
                if (text != null) ReplaceSelection(text); e.CancelCommand();
            });
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, delegate(object s, ExecutedRoutedEventArgs e) { UndoEdit(); e.Handled = true; }, delegate(object s, CanExecuteRoutedEventArgs e) { e.CanExecute = undo.Count > 0; e.Handled = true; }));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, delegate(object s, ExecutedRoutedEventArgs e) { RedoEdit(); e.Handled = true; }, delegate(object s, CanExecuteRoutedEventArgs e) { e.CanExecute = redo.Count > 0; e.Handled = true; }));
            BindFormat(EditingCommands.ToggleBold, "**"); BindFormat(EditingCommands.ToggleItalic, "*"); BindFormat(EditingCommands.ToggleUnderline, "**");
            CommandBindings.Add(new CommandBinding(EditingCommands.ToggleBullets, delegate { PrefixLine("- "); }));
            CommandBindings.Add(new CommandBinding(EditingCommands.ToggleNumbering, delegate { PrefixLine("1. "); }));
            ContextMenu = new ContextMenu { Visibility = Visibility.Collapsed };
            ContextMenuOpening += delegate(object sender, ContextMenuEventArgs e) { e.Handled = true; OpenEditMenu(); };
            ready = true; LoadMarkdown("");
        }
        void BindFormat(RoutedCommand command, string marker)
        { CommandBindings.Add(new CommandBinding(command, delegate(object s, ExecutedRoutedEventArgs e) { WrapSelection(marker); e.Handled = true; })); }
        public void LoadMarkdown(string text)
        { Load(text, 0); undo.Clear(); redo.Clear(); }
        void Load(string text, int caret)
        {
            changing = true;
            try
            {
                source = Normalize(text);
                FlowDocument document = new FlowDocument { PagePadding = new Thickness(1, 2, 7, 5), ColumnWidth = 1000000, FontFamily = new FontFamily(family + ", Microsoft YaHei UI"), FontSize = size };
                foreach (string line in source.Split('\n')) document.Blocks.Add(new Paragraph(new Run(line)));
                Document = document; Selection.Select(At(Math.Min(caret, source.Length)), At(Math.Min(caret, source.Length))); lastCaret = Math.Min(caret, source.Length);
            }
            finally { changing = false; }
            RefreshFormatting();
        }
        public void ApplyAppearance(Note note)
        {
            palette = Palette.Get(note.Theme); size = note.FontSize; family = note.Font; bold = note.Bold;
            Foreground = Ui.Brush(palette.Ink); CaretBrush = Ui.Brush(palette.Ink); RefreshFormatting();
        }
        protected override void OnTextChanged(TextChangedEventArgs e)
        {
            base.OnTextChanged(e);
            if (!ready || changing || formatting) return;
            string next = ReadDocument();
            if (next == source) return;
            bool singleCharacter = Math.Abs(next.Length - source.Length) == 1 && next.IndexOf('\n') == source.IndexOf('\n');
            if (!singleCharacter || undo.Count == 0 || (DateTime.UtcNow - lastInput).TotalMilliseconds > 700)
                undo.Push(new Snapshot { Text = source, Caret = Math.Min(lastCaret, source.Length) });
            redo.Clear(); source = next; lastInput = DateTime.UtcNow; lastCaret = Offset(CaretPosition);
            if (SourceChanged != null) SourceChanged(this, EventArgs.Empty); QueueFormat();
        }
        public static string Normalize(string text) { return (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'); }
        string ReadDocument()
        {
            string text = Normalize(new TextRange(Document.ContentStart, Document.ContentEnd).Text);
            return text.EndsWith("\n", StringComparison.Ordinal) ? text.Substring(0, text.Length - 1) : text;
        }
        int Offset(TextPointer pointer)
        { if (pointer == null || Document == null) return 0; return Math.Min(source.Length, Normalize(new TextRange(Document.ContentStart, pointer).Text).Length); }
        public static TextPointer InParagraph(Paragraph paragraph, int offset)
        {
            TextPointer cursor = paragraph.ContentStart;
            while (cursor != null && cursor.CompareTo(paragraph.ContentEnd) < 0)
            {
                if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    int length = cursor.GetTextRunLength(LogicalDirection.Forward);
                    if (offset <= length) return cursor.GetPositionAtOffset(offset, LogicalDirection.Forward);
                    offset -= length; cursor = cursor.GetPositionAtOffset(length, LogicalDirection.Forward);
                }
                else cursor = cursor.GetNextContextPosition(LogicalDirection.Forward);
            }
            return paragraph.ContentEnd;
        }
        TextPointer At(int offset)
        {
            foreach (Paragraph p in Document.Blocks.OfType<Paragraph>())
            {
                int length = Normalize(new TextRange(p.ContentStart, p.ContentEnd).Text).TrimEnd('\n').Length;
                if (offset <= length) return InParagraph(p, offset);
                offset -= length + 1;
            }
            return Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        }
        void QueueFormat() { if (!ready || changing || formatting) return; formatTimer.Stop(); formatTimer.Start(); }
        public void AttachAdorner()
        {
            AdornerLayer layer = AdornerLayer.GetAdornerLayer(this);
            if (layer != null && adornment == null) { adornment = new MarkdownAdorner(this); layer.Add(adornment); }
            if (adornment != null) adornment.InvalidateVisual();
        }
        public void RefreshFormatting()
        {
            if (!ready || changing || formatting || composing || Document == null) return;
            formatting = true;
            TextPointer selectedStart = Selection.Start, selectedEnd = Selection.End;
            try
            {
                Lines = MarkdownSyntax.Parse(source);
                Paragraph active = IsKeyboardFocusWithin ? CaretPosition.Paragraph : null;
                TextRange all = new TextRange(Document.ContentStart, Document.ContentEnd); all.ClearAllProperties();
                Document.FontFamily = new FontFamily(family + ", Microsoft YaHei UI"); Document.FontSize = size;
                Document.Foreground = Ui.Brush(palette.Ink); Document.FontWeight = bold ? FontWeights.Medium : FontWeights.Normal;
                int index = 0;
                foreach (Paragraph p in Document.Blocks.OfType<Paragraph>().ToList())
                {
                    if (index >= Lines.Count) break; MdLine line = Lines[index++]; bool editing = p == active;
                    p.Margin = new Thickness(0, 0, 0, 5); p.Padding = new Thickness(0); p.LineHeight = size * 1.65;
                    p.Background = Brushes.Transparent; p.BorderThickness = new Thickness(0); p.TextIndent = 0;
                    if (line.Raw.Length == 0 && !line.Code) { p.LineHeight = Math.Max(5, size * 0.45); p.Margin = new Thickness(0, 0, 0, 3); }
                    if (line.Code)
                    {
                        p.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"); p.FontSize = Math.Max(12, size - 1); p.Background = Ui.Brush(palette.Line); p.Margin = new Thickness(0); p.Padding = new Thickness(9, 1, 9, 1);
                        if (line.Fence && !editing) { Mark(p, 0, line.Raw.Length, false); p.LineHeight = 3; p.Padding = new Thickness(9, 0, 9, 0); }
                        continue;
                    }
                    if (line.Rule)
                    { if (!editing) { Mark(p, 0, line.Raw.Length, false); p.LineHeight = 10; p.Margin = new Thickness(0, 5, 0, 9); } continue; }
                    if (line.Heading > 0)
                    {
                        p.FontSize = Math.Min(38, size * (line.Heading == 1 ? 1.5 : line.Heading == 2 ? 1.25 : 1.1)); p.FontWeight = FontWeights.SemiBold;
                        p.LineHeight = p.FontSize * 1.4; p.Margin = new Thickness(0, 5, 0, 10);
                    }
                    if (line.Task || line.Bullet || line.Number.Length > 0) p.Margin = new Thickness(editing ? 0 : 24, 0, 0, 5);
                    if (line.Quote) { p.Margin = new Thickness(editing ? 0 : 14, 0, 0, 5); p.Foreground = Ui.Brush(palette.Muted); }
                    if (line.Prefix > 0) Mark(p, 0, line.Prefix, editing);
                    if (line.Task && line.Checked)
                    { Range(p, line.Prefix, line.Raw.Length - line.Prefix).ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Strikethrough); Range(p, line.Prefix, line.Raw.Length - line.Prefix).ApplyPropertyValue(TextElement.ForegroundProperty, Ui.Brush(palette.Muted)); }
                    foreach (MdSpan span in line.Spans.Where(s => s.Kind != "marker"))
                    {
                        TextRange range = Range(p, span.Start, span.Length);
                        if (span.Kind == "bold" || span.Kind == "bolditalic") range.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                        if (span.Kind == "italic" || span.Kind == "bolditalic") range.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Italic);
                        if (span.Kind == "strike") range.ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Strikethrough);
                        if (span.Kind == "code") { range.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily("Consolas, Microsoft YaHei UI")); range.ApplyPropertyValue(TextElement.BackgroundProperty, Ui.Brush(palette.Line)); }
                        if (span.Kind == "link") { range.ApplyPropertyValue(TextElement.ForegroundProperty, Ui.Brush(palette.Accent)); range.ApplyPropertyValue(Inline.TextDecorationsProperty, TextDecorations.Underline); }
                    }
                    foreach (MdSpan span in line.Spans.Where(s => s.Kind == "marker")) Mark(p, span.Start, span.Length, editing);
                }
                Selection.Select(selectedStart, selectedEnd);
            }
            finally { formatting = false; if (adornment != null) adornment.InvalidateVisual(); }
        }
        static TextRange Range(Paragraph p, int start, int length)
        { return new TextRange(InParagraph(p, Math.Max(0, start)), InParagraph(p, Math.Max(0, start + length))); }
        void Mark(Paragraph p, int start, int length, bool editing)
        {
            if (length <= 0) return; TextRange range = Range(p, start, length);
            range.ApplyPropertyValue(TextElement.ForegroundProperty, editing ? Ui.Brush(palette.Muted) : Brushes.Transparent);
            if (!editing) range.ApplyPropertyValue(TextElement.FontSizeProperty, 0.1);
        }
        void Change(string next, int caret, bool record)
        {
            if (record) { undo.Push(new Snapshot { Text = source, Caret = Offset(CaretPosition) }); redo.Clear(); }
            Load(next, caret); lastInput = DateTime.MinValue;
            if (SourceChanged != null) SourceChanged(this, EventArgs.Empty);
        }
        public void ReplaceSelection(string text)
        {
            int start = Offset(Selection.Start), end = Offset(Selection.End); text = Normalize(text);
            Change(source.Substring(0, start) + text + source.Substring(end), start + text.Length, true);
        }
        public void WrapSelection(string marker)
        {
            int start = Offset(Selection.Start), end = Offset(Selection.End); string chosen = source.Substring(start, end - start);
            if (chosen.StartsWith(marker, StringComparison.Ordinal) && chosen.EndsWith(marker, StringComparison.Ordinal) && chosen.Length >= 2 * marker.Length)
            {
                string inner = chosen.Substring(marker.Length, chosen.Length - 2 * marker.Length);
                Change(source.Substring(0, start) + inner + source.Substring(end), start + inner.Length, true);
                Selection.Select(At(start), At(start + inner.Length));
            }
            else
            {
                Change(source.Substring(0, start) + marker + chosen + marker + source.Substring(end), start + marker.Length + chosen.Length, true);
                Selection.Select(At(start + marker.Length), At(start + marker.Length + chosen.Length));
            }
        }
        public void PrefixLine(string prefix)
        {
            int caret = Offset(CaretPosition), start = caret > 0 ? source.LastIndexOf('\n', caret - 1) : -1; start = start < 0 ? 0 : start + 1;
            Change(source.Insert(start, prefix), caret + prefix.Length, true);
        }
        public void ToggleTask(int index)
        {
            List<MdLine> parsed = MarkdownSyntax.Parse(source); if (index < 0 || index >= parsed.Count || !parsed[index].Task) return;
            MdLine line = parsed[index]; int at = line.Start + line.CheckPosition; char[] chars = source.ToCharArray(); chars[at] = line.Checked ? ' ' : 'x';
            Change(new String(chars), Offset(CaretPosition), true);
        }
        public void UndoEdit()
        {
            if (undo.Count == 0) return; redo.Push(new Snapshot { Text = source, Caret = Offset(CaretPosition) }); Snapshot state = undo.Pop(); Change(state.Text, state.Caret, false);
        }
        public void RedoEdit()
        {
            if (redo.Count == 0) return; undo.Push(new Snapshot { Text = source, Caret = Offset(CaretPosition) }); Snapshot state = redo.Pop(); Change(state.Text, state.Caret, false);
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (composing || e.Key == Key.ImeProcessed) { base.OnPreviewKeyDown(e); return; }
            ModifierKeys modifiers = Keyboard.Modifiers;
            if (e.Key == Key.Tab && modifiers == ModifierKeys.None)
            {
                e.Handled = true; if (e.IsRepeat) return;
                if (doubleTab.Press(DateTime.UtcNow, false)) { tabTimer.Stop(); if (TemplatesRequested != null) TemplatesRequested(this, EventArgs.Empty); }
                else { tabTimer.Stop(); tabTimer.Start(); }
                return;
            }
            if (tabTimer.IsEnabled) { tabTimer.Stop(); doubleTab.Reset(); ReplaceSelection("\t"); }
            if (modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.B) { WrapSelection("**"); e.Handled = true; }
                else if (e.Key == Key.I) { WrapSelection("*"); e.Handled = true; }
                else if (e.Key == Key.Z) { UndoEdit(); e.Handled = true; }
                else if (e.Key == Key.Y) { RedoEdit(); e.Handled = true; }
                else if (e.Key == Key.Enter) { ToggleTask(LineIndex(Offset(CaretPosition))); e.Handled = true; }
            }
            if (!e.Handled && modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.X) { WrapSelection("~~"); e.Handled = true; }
            if (!e.Handled && e.Key == Key.Enter && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
            {
                int index = LineIndex(Offset(CaretPosition)); List<MdLine> parsed = MarkdownSyntax.Parse(source); MdLine line = parsed[Math.Min(index, parsed.Count - 1)];
                if (modifiers == ModifierKeys.None && line.Continuation.Length > 0 && line.Raw.Substring(Math.Min(line.Prefix, line.Raw.Length)).Trim().Length == 0)
                    Change(source.Remove(line.Start, line.Raw.Length), line.Start, true);
                else ReplaceSelection("\n" + (modifiers == ModifierKeys.None ? line.Continuation : ""));
                e.Handled = true;
            }
            base.OnPreviewKeyDown(e);
        }
        static int LineIndexAt(string text, int offset) { int n = 0; for (int i = 0; i < Math.Min(offset, text.Length); i++) if (text[i] == '\n') n++; return n; }
        int LineIndex(int offset) { return LineIndexAt(source, offset); }
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && adornment != null)
            {
                Point point = e.GetPosition(this);
                foreach (TaskTarget target in adornment.Targets) if (target.Bounds.Contains(point)) { ToggleTask(target.Line); e.Handled = true; return; }
            }
            base.OnPreviewMouseDown(e);
        }
        void OpenEditMenu()
        {
            CompactMenu menu = new CompactMenu(); menu.Owner = Window.GetWindow(this);
            menu.Add("加粗", "bold", delegate { Focus(); WrapSelection("**"); }, "Ctrl+B");
            menu.Add("斜体", "italic", delegate { Focus(); WrapSelection("*"); }, "Ctrl+I");
            menu.Add("待办列表", "list", delegate { Focus(); PrefixLine("- [ ] "); }); menu.Separator();
            menu.Add("复制", "copy", delegate { if (!Selection.IsEmpty) Clipboard.SetText(Selection.Text); }, "Ctrl+C");
            menu.Add("粘贴", "paste", delegate { Focus(); if (Clipboard.ContainsText()) ReplaceSelection(Clipboard.GetText()); }, "Ctrl+V");
            menu.ShowAtCursor();
        }
        public sealed class TaskTarget { public Rect Bounds; public int Line; }
        sealed class MarkdownAdorner : Adorner
        {
            readonly MarkdownEditor editor;
            public List<TaskTarget> Targets = new List<TaskTarget>();
            public MarkdownAdorner(MarkdownEditor editor) : base(editor) { this.editor = editor; IsHitTestVisible = false; }
            protected override void OnRender(DrawingContext drawing)
            {
                Targets.Clear(); if (editor.Document == null) return;
                drawing.PushClip(new RectangleGeometry(new Rect(0, 0, Math.Max(0, ActualWidth - 10), Math.Max(0, ActualHeight))));
                Paragraph active = editor.IsKeyboardFocusWithin ? editor.CaretPosition.Paragraph : null; int index = 0;
                foreach (Paragraph p in editor.Document.Blocks.OfType<Paragraph>())
                {
                    if (index >= editor.Lines.Count) break; int lineIndex = index; MdLine line = editor.Lines[index++];
                    if (p == active) continue;
                    Rect rect;
                    try { rect = InParagraph(p, Math.Min(line.Raw.Length, line.Prefix + 1)).GetCharacterRect(LogicalDirection.Backward); } catch (InvalidOperationException) { continue; }
                    if (rect.IsEmpty || rect.Bottom < 0 || rect.Top > ActualHeight) continue;
                    double y = rect.Y + Math.Max(0, (rect.Height - 15) / 2);
                    Brush accent = Ui.Brush(editor.palette.Accent), muted = Ui.Brush(editor.palette.Muted);
                    if (line.Task)
                    {
                        Rect box = new Rect(Math.Max(0, rect.X - 23), y, 15, 15);
                        drawing.DrawRoundedRectangle(line.Checked ? accent : Brushes.Transparent, new Pen(line.Checked ? accent : muted, 1.1), box, 4, 4);
                        if (line.Checked)
                        {
                            StreamGeometry tick = new StreamGeometry(); using (StreamGeometryContext geometry = tick.Open()) { geometry.BeginFigure(new Point(box.X + 3.5, box.Y + 7.5), false, false); geometry.LineTo(new Point(box.X + 6.3, box.Y + 10.3), true, false); geometry.LineTo(new Point(box.X + 11.5, box.Y + 4.7), true, false); }
                            drawing.DrawGeometry(null, new Pen(Ui.Brush(editor.palette.Paper), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tick);
                        }
                        Targets.Add(new TaskTarget { Bounds = new Rect(box.X - 4, box.Y - 4, 23, 23), Line = lineIndex });
                    }
                    else if (line.Bullet) drawing.DrawEllipse(accent, null, new Point(Math.Max(4, rect.X - 15), y + 7.5), 2.2, 2.2);
                    else if (line.Number.Length > 0)
                    {
                        FormattedText number = new FormattedText(line.Number, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(Ui.InterfaceFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), editor.size * 0.83, muted, 1.0);
                        drawing.DrawText(number, new Point(Math.Max(0, rect.X - number.Width - 7), y - 1));
                    }
                    else if (line.Quote) drawing.DrawRoundedRectangle(Ui.Brush(editor.palette.Line), null, new Rect(Math.Max(0, rect.X - 13), rect.Y, 3, editor.size * 1.65), 1, 1);
                    else if (line.Rule) drawing.DrawLine(new Pen(Ui.Brush(editor.palette.Line), 1), new Point(1, rect.Y + 6), new Point(Math.Max(1, ActualWidth - 20), rect.Y + 6));
                }
                drawing.Pop();
            }
        }
    }
}
