using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;
using FlowList = System.Windows.Documents.List;

namespace LightNote
{
    public sealed class QuickNoteEditor : Grid
    {
        internal readonly RichTextBox Input;
        readonly TextBlock hint;
        readonly Button bold, italic, bullets, numbers, toTasks;
        readonly StackPanel formats, history;
        Brush selected;
        Note current;
        bool loading;
        string originalText, originalFormat, initialText, initialFormat;
        public event EventHandler Edited;
        public event Action<string> DraftRequested;

        public QuickNoteEditor()
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            RowDefinitions.Add(new RowDefinition());
            Input = new RichTextBox {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                IsDocumentEnabled = false, AllowDrop = false, AcceptsReturn = true, FocusVisualStyle = null,
                IsInactiveSelectionHighlightEnabled = true, UndoLimit = 100
            };
            AutomationProperties.SetName(Input, "笔记内容");
            SpellCheck.SetIsEnabled(Input, false);
            DataObject.AddPastingHandler(Input, PasteText);
            SetRow(Input, 1); Children.Add(Input);
            hint = Ui.Text("写笔记…", 14, Palette.All[0].Muted);
            hint.IsHitTestVisible = false;
            hint.VerticalAlignment = VerticalAlignment.Top; hint.Margin = new Thickness(4, 6, 0, 0);
            SetRow(hint, 1); Children.Add(hint);

            var tools = new Grid();
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tools.ColumnDefinitions.Add(new ColumnDefinition());
            tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            formats = new StackPanel { Orientation = Orientation.Horizontal };
            history = new StackPanel { Orientation = Orientation.Horizontal };
            tools.Children.Add(formats); SetColumn(history, 2); tools.Children.Add(history); Children.Add(tools);
            bold = Tool(formats, "加粗  Ctrl+B", EditingCommands.ToggleBold,
                "M4,2 H8.5 C13,2 13,7.7 8.5,7.7 H4 M4,2 V14 H9 C14,14 14,7.7 9,7.7");
            italic = Tool(formats, "斜体  Ctrl+I", EditingCommands.ToggleItalic, "M7,2 H13 M3,14 H9 M10,2 L6,14");
            bullets = Tool(formats, "添加或取消项目符号", EditingCommands.ToggleBullets,
                "M1.5,3 h.4 M1.5,8 h.4 M1.5,13 h.4 M5.5,3 H14.5 M5.5,8 H14.5 M5.5,13 H14.5");
            numbers = Tool(formats, "添加或取消编号", EditingCommands.ToggleNumbering,
                "M1,3 L2.3,2 V6 M1.2,6 H3.5 M.8,10 C1,8.1 4.6,8.8 3.3,10.6 L.8,13.5 H3.6 M6.5,4 H15 M6.5,11 H15");
            Tool(history, "撤销  Ctrl+Z", ApplicationCommands.Undo, "M5,2 L1.5,5.5 5,9 M2,5.5 H10 C16,5.5 16,13.5 10,13.5 H7");
            Tool(history, "重做  Ctrl+Y", ApplicationCommands.Redo, "M11,2 L14.5,5.5 11,9 M14,5.5 H6 C0,5.5 0,13.5 6,13.5 H9");
            toTasks = Ui.Button("转为任务", "选中文字后复制到任务草稿，每行一条，原文保留。", CopyToDrafts);
            toTasks.Margin = new Thickness(5, 0, 0, 0);
            toTasks.HorizontalAlignment = HorizontalAlignment.Left; toTasks.VerticalAlignment = VerticalAlignment.Center;
            toTasks.Focusable = false; toTasks.MinHeight = 25;
            toTasks.Padding = new Thickness(8, 1, 8, 1); toTasks.FontSize = 12;
            SetColumn(toTasks, 1); tools.Children.Add(toTasks);
            foreach (Button tool in formats.Children.OfType<Button>().Concat(history.Children.OfType<Button>()).Concat(new[] { toTasks }))
            {
                ToolTipService.SetInitialShowDelay(tool, 260);
                ToolTipService.SetShowOnDisabled(tool, true);
            }
            Input.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter || Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift) || !toTasks.IsEnabled) return;
                e.Handled = true;
                if (!e.IsRepeat) CopyToDrafts();
            };
            Input.TextChanged += delegate { if (!loading && current != null) SaveEdits(); };
            Input.SelectionChanged += delegate { if (!loading) UpdateTools(); };
            // Toggling a style for the next character doesn't move the caret or edit the text.
            Input.AddHandler(CommandManager.ExecutedEvent, new ExecutedRoutedEventHandler(delegate { if (!loading) UpdateTools(); }), true);
            ApplyAppearance(new Note());
        }

        // Give the native paste command only text. Keep its caret positioning and undo behavior.
        static void PasteText(object sender, DataObjectPastingEventArgs e)
        {
            string text = e.DataObject.GetData(DataFormats.UnicodeText) as string ??
                e.DataObject.GetData(DataFormats.Text) as string;
            if (String.IsNullOrEmpty(text)) { e.CancelCommand(); return; }
            text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u2028', '\n').Replace('\u2029', '\n');
            e.DataObject = new DataObject(DataFormats.UnicodeText, text.Replace("\n", "\r\n"));
            e.FormatToApply = DataFormats.UnicodeText;
        }

        // TextSelection.Text inserts synthetic "1.\t" and bullet markers for native WPF lists.
        // Read only the selected characters and real line boundaries. A typed "1." is still text.
        static IEnumerable<string> SelectedChunks(TextSelection selection)
        {
            TextPointer cursor = selection.Start, end = selection.End;
            while (cursor != null && cursor.CompareTo(end) < 0)
            {
                var kind = cursor.GetPointerContext(LogicalDirection.Forward);
                if (kind == TextPointerContext.Text)
                {
                    string run = cursor.GetTextInRun(LogicalDirection.Forward);
                    int length = Math.Min(run.Length, cursor.GetOffsetToPosition(end));
                    yield return run.Substring(0, length);
                }
                else if ((kind == TextPointerContext.ElementEnd && cursor.GetAdjacentElement(LogicalDirection.Forward) is Paragraph) ||
                    (kind == TextPointerContext.ElementStart && cursor.GetAdjacentElement(LogicalDirection.Forward) is LineBreak))
                    yield return "\n";
                cursor = cursor.GetNextContextPosition(LogicalDirection.Forward);
            }
        }

        void CopyToDrafts()
        {
            if (DraftRequested == null || Input.Selection.IsEmpty) return;
            string text = String.Concat(SelectedChunks(Input.Selection)).Trim();
            if (text.Length == 0) return;
            DraftRequested(text);
            if (!IsVisible) Input.CaretPosition = Input.Selection.End;
        }

        Button Tool(Panel parent, string label, RoutedCommand command, string path)
        {
            Button tool = Ui.Button("", label, delegate { Input.Focus(); });
            tool.Focusable = false; tool.CommandTarget = Input; tool.Command = command;
            tool.MinHeight = tool.Height = tool.Width = 26;
            tool.Margin = new Thickness(0, 0, 1, 0); tool.Padding = new Thickness(3);
            tool.Content = new System.Windows.Shapes.Path {
                Data = Geometry.Parse(path), Width = 16, Height = 16, Stretch = Stretch.None,
                StrokeThickness = command == EditingCommands.ToggleBold ? 1.9 : (command == EditingCommands.ToggleNumbering ? 1.15 : 1.5),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            parent.Children.Add(tool); return tool;
        }

        void UpdateTools()
        {
            bool canCopy = !Input.Selection.IsEmpty && SelectedChunks(Input.Selection).Any(s => !String.IsNullOrWhiteSpace(s));
            if (toTasks.IsEnabled != canCopy)
            {
                toTasks.IsEnabled = canCopy;
                toTasks.ToolTip = canCopy ? "复制到任务草稿，每行一条，原文保留。  Ctrl+Shift+Enter" : "先选中要转为任务的文字，每行一条。";
            }
            object weight = Input.Selection.GetPropertyValue(TextElement.FontWeightProperty);
            bold.Background = weight is FontWeight && ((FontWeight)weight).ToOpenTypeWeight() >= 600 ? selected : Brushes.Transparent;
            italic.Background = Object.Equals(Input.Selection.GetPropertyValue(TextElement.FontStyleProperty), FontStyles.Italic) ? selected : Brushes.Transparent;
            Paragraph p = Input.Selection.Start.Paragraph;
            ListItem item = p == null ? null : p.Parent as ListItem;
            FlowList list = item == null ? null : item.Parent as FlowList;
            numbers.Background = list != null && NoteFormat.Numbered(list) ? selected : Brushes.Transparent;
            bullets.Background = list != null && !NoteFormat.Numbered(list) ? selected : Brushes.Transparent;
        }

        public void ApplyAppearance(Note note)
        {
            bool previous = loading;
            loading = true;
            try { ApplyPaletteAndFont(note); }
            finally { loading = previous; }
            UpdateTools();
        }

        void ApplyPaletteAndFont(Note note)
        {
            Palette palette = Palette.Get(note.Theme);
            selected = Ui.Brush(palette.Line);
            Brush accent = Ui.Brush(palette.Accent);
            toTasks.Background = selected; toTasks.Foreground = accent;
            foreach (Button tool in formats.Children.OfType<Button>().Concat(history.Children.OfType<Button>()))
                ((System.Windows.Shapes.Path)tool.Content).Stroke = accent;
            hint.Foreground = Ui.Brush(palette.Muted); hint.FontSize = Math.Min(16, note.FontSize);
            Input.CaretBrush = Input.Foreground = Ui.Brush(palette.Ink);
            Input.SelectionBrush = accent; Input.SelectionOpacity = palette.Key == "dark" ? .36 : .22;
            Input.FontFamily = new FontFamily(note.Font + ", Microsoft YaHei UI");
            Input.FontSize = note.FontSize;
            Input.FontWeight = note.Bold ? FontWeights.Bold : FontWeights.Normal;
            Input.Resources["NoteHeadingSize"] = note.FontSize * 1.18;
            Input.Resources["NoteCodeBackground"] = selected;
        }

        public void FocusEditor() { Input.Focus(); }

        internal void InsertOutline(string[] lines)
        {
            if (current == null || lines == null) return;
            string[] names = lines.Where(line => !String.IsNullOrWhiteSpace(line))
                .Select(line => line.Trim().Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ')).ToArray();
            if (names.Length == 0) return;
            Paragraph firstBody = null;
            Input.BeginChange();
            try
            {
                // Preserve selected text and the rich formatting on both sides of the caret.
                TextPointer at = Input.Selection.End.GetInsertionPosition(LogicalDirection.Backward);
                Paragraph currentLine = at == null ? null : at.Paragraph;
                // Ctrl+A, Delete can leave a FlowDocument with no paragraph.
                if (currentLine == null)
                {
                    currentLine = new Paragraph();
                    Input.Document.Blocks.Add(currentLine);
                    at = currentLine.ContentStart;
                }
                Input.Selection.Select(at, at);
                bool before = new TextRange(currentLine.ContentStart, at).Text.Length == 0;
                bool after = new TextRange(at, currentLine.ContentEnd).Text.Length == 0;
                if (!before && !after) at.InsertParagraphBreak();
                Block anchor = currentLine;
                // At a list boundary, put the outline outside the list, keeping its numbering intact.
                while (before != after && anchor.Parent is ListItem)
                {
                    var item = (ListItem)anchor.Parent;
                    if (before && (item.PreviousListItem != null || anchor.PreviousBlock != null)) break;
                    if (after && (item.NextListItem != null || anchor.NextBlock != null)) break;
                    anchor = (FlowList)item.Parent;
                }
                BlockCollection blocks = anchor.SiblingBlocks;
                Block previous = before ? anchor.PreviousBlock : anchor;
                foreach (string name in names)
                {
                    var heading = NoteFormat.OutlineHeading(name);
                    var body = new Paragraph();
                    if (previous == null) blocks.InsertBefore(anchor, heading);
                    else blocks.InsertAfter(previous, heading);
                    blocks.InsertAfter(heading, body);
                    if (firstBody == null) firstBody = body;
                    previous = body;
                }
                if (before && after) blocks.Remove(currentLine);
                Input.CaretPosition = firstBody.ContentStart;
            }
            finally { Input.EndChange(); }
            if (Input.IsVisible) { Input.Focus(); firstBody.BringIntoView(); }
        }

        public void LoadNote(Note note)
        {
            if (note == null) throw new ArgumentNullException("note");
            loading = true;
            try
            {
                originalText = note.Markdown; originalFormat = note.RichText;
                Input.Document = NoteFormat.Read(originalText ?? "", originalFormat);
                ApplyPaletteAndFont(note);
                Input.CaretPosition = Input.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                initialFormat = NoteFormat.Write(Input.Document, out initialText);
                current = note; hint.Text = String.IsNullOrEmpty(note.JournalDate) ? "写笔记…" : "写日志…"; ShowHint(initialText);
            }
            finally { loading = false; }
            UpdateTools();
        }

        void ShowHint(string text)
        {
            hint.Visibility = text.Length == 0 && !(Input.Document.Blocks.FirstBlock is FlowList)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        void SaveEdits()
        {
            string text;
            string format = NoteFormat.Write(Input.Document, out text);
            ShowHint(text); UpdateTools();
            // An undo back to the original appearance must also restore any legacy Markdown verbatim.
            if (text == initialText && format == initialFormat) { text = originalText; format = originalFormat; }
            if (current.Markdown == text && current.RichText == format) return;
            current.Markdown = text; current.RichText = format;
            if (Edited != null) Edited(this, EventArgs.Empty);
        }
    }

    // Only the text lives in Note.Markdown. A small, flat sequence of validated marks describes
    // paragraph boundaries, lists and runs. No stored markup is ever executed or loaded as XAML.
    static class NoteFormat
    {
        [DataContract]
        sealed class Mark
        {
            [DataMember(Name = "k", EmitDefaultValue = false)] public string Kind;
            [DataMember(Name = "n", EmitDefaultValue = false)] public int Count;
            [DataMember(Name = "f", EmitDefaultValue = false)] public int Flags;
            // Left alignment is zero, so existing paragraph records need no migration.
            [DataMember(Name = "a", EmitDefaultValue = false)] public TextAlignment Alignment;
        }
        const int Bold = 1, Italic = 2, Underline = 4, Strike = 8, Code = 16, Heading = 32, Regular = 64, Hidden = 128;
        const string Version = "1:";
        static readonly FontFamily Mono = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(List<Mark>));

        static FlowDocument Document()
        {
            FlowDocument document = new FlowDocument { PagePadding = new Thickness(2, 4, 7, 4) };
            Style paragraph = new Style(typeof(Paragraph));
            paragraph.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0, 0, 0, 4)));
            document.Resources[typeof(Paragraph)] = paragraph;
            Style list = new Style(typeof(FlowList));
            list.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
            list.Setters.Add(new Setter(Block.PaddingProperty, new Thickness(25, 0, 0, 0)));
            document.Resources[typeof(FlowList)] = list;
            return document;
        }

        public static FlowDocument Read(string text, string format)
        {
            if (format == null) return ImportMarkdown(text);
            if (format.StartsWith(Version, StringComparison.Ordinal))
            {
                try
                {
                    using (MemoryStream data = new MemoryStream(Encoding.UTF8.GetBytes(format.Substring(Version.Length))))
                    {
                        List<Mark> marks = Serializer.ReadObject(data) as List<Mark>;
                        FlowDocument restored = Restore(text, marks);
                        if (restored != null) return restored;
                    }
                }
                catch (SerializationException) { }
                catch (XmlException) { }
                catch (FormatException) { }
                catch (ArgumentException) { }
                catch (OverflowException) { }
            }
            // Unknown or damaged formatting must never change the plain text or reinterpret it as syntax.
            FlowDocument plain = Document();
            foreach (string line in text.Split('\n')) plain.Blocks.Add(new Paragraph(new Run(line)));
            return plain;
        }

        static FlowDocument Restore(string text, List<Mark> marks)
        {
            if (marks == null) return null;
            FlowDocument document = Document();
            BlockCollection blocks = document.Blocks;
            Stack<BlockCollection> parents = new Stack<BlockCollection>();
            Stack<FlowList> lists = new Stack<FlowList>();
            Paragraph paragraph = null;
            int index = 0, paragraphs = 0;
            foreach (Mark mark in marks)
            {
                if (mark == null) return null;
                if (mark.Alignment != TextAlignment.Left &&
                    (mark.Kind != "p" || !Enum.IsDefined(typeof(TextAlignment), mark.Alignment))) return null;
                switch (mark.Kind)
                {
                    case "p":
                        if (blocks == null) return null;
                        if (paragraphs++ > 0 && (index >= text.Length || text[index++] != '\n')) return null;
                        paragraph = new Paragraph();
                        if (mark.Alignment != TextAlignment.Left) paragraph.TextAlignment = mark.Alignment;
                        blocks.Add(paragraph); break;
                    case "ul":
                    case "ol":
                        if (blocks == null || lists.Count >= 64 || mark.Count < 0) return null;
                        FlowList list = new FlowList { MarkerStyle = mark.Kind == "ul" ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal, StartIndex = Math.Max(1, mark.Count) };
                        blocks.Add(list); parents.Push(blocks); lists.Push(list); blocks = null; paragraph = null; break;
                    case "item":
                        if (lists.Count == 0) return null;
                        ListItem item = new ListItem(); lists.Peek().ListItems.Add(item); blocks = item.Blocks; paragraph = null; break;
                    case "end":
                        if (lists.Count == 0 || lists.Pop().ListItems.Count == 0) return null;
                        blocks = parents.Pop(); paragraph = null; break;
                    case "br":
                        if (paragraph == null || index >= text.Length || text[index++] != '\n') return null;
                        paragraph.Inlines.Add(new LineBreak()); break;
                    case null:
                        if (paragraph == null || mark.Count <= 0 || mark.Count > text.Length - index || mark.Flags < 0 || mark.Flags >= Hidden ||
                            (mark.Flags & (Bold | Regular)) == (Bold | Regular)) return null;
                        if (index + mark.Count < text.Length && Char.IsSurrogatePair(text, index + mark.Count - 1)) return null;
                        AddRun(paragraph, text.Substring(index, mark.Count), mark.Flags); index += mark.Count; break;
                    default: return null;
                }
            }
            return paragraphs > 0 && index == text.Length && lists.Count == 0 ? document : null;
        }

        public static bool Numbered(FlowList list)
        {
            return list.MarkerStyle != TextMarkerStyle.Disc && list.MarkerStyle != TextMarkerStyle.Circle && list.MarkerStyle != TextMarkerStyle.Square
                && list.MarkerStyle != TextMarkerStyle.Box && list.MarkerStyle != TextMarkerStyle.None;
        }

        public static string Write(FlowDocument document, out string text)
        {
            StringBuilder plain = new StringBuilder();
            List<Mark> marks = new List<Mark>(); bool first = true;
            CaptureBlocks(document.Blocks, marks, plain, ref first);
            if (marks.Count == 0) marks.Add(new Mark { Kind = "p" });
            text = plain.ToString();
            using (MemoryStream stream = new MemoryStream())
            {
                Serializer.WriteObject(stream, marks);
                return Version + Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
            }
        }

        static void CaptureBlocks(BlockCollection blocks, List<Mark> marks, StringBuilder plain, ref bool first)
        {
            foreach (Block block in blocks)
            {
                Paragraph p = block as Paragraph;
                FlowList list = block as FlowList;
                Section section = block as Section;
                if (p != null)
                {
                    if (!first) plain.Append('\n'); first = false;
                    marks.Add(new Mark { Kind = "p", Alignment = p.TextAlignment });
                    CaptureInlines(p.Inlines, marks, plain, 0);
                }
                else if (list != null)
                {
                    marks.Add(new Mark { Kind = Numbered(list) ? "ol" : "ul", Count = list.StartIndex });
                    foreach (ListItem item in list.ListItems)
                    {
                        marks.Add(new Mark { Kind = "item" }); CaptureBlocks(item.Blocks, marks, plain, ref first);
                    }
                    marks.Add(new Mark { Kind = "end" });
                }
                else if (section != null) CaptureBlocks(section.Blocks, marks, plain, ref first);
            }
        }

        static void CaptureInlines(InlineCollection inlines, List<Mark> marks, StringBuilder plain, int decorations)
        {
            foreach (Inline inline in inlines)
            {
                int flags = decorations;
                // Appearance is inherited from the editor. Store only the writer's local overrides.
                if (inline.ReadLocalValue(TextElement.FontWeightProperty) != DependencyProperty.UnsetValue || inline is System.Windows.Documents.Bold)
                    flags = (flags & ~(Bold | Regular)) | (inline.FontWeight.ToOpenTypeWeight() >= 600 ? Bold : Regular);
                if (inline.TextDecorations != null)
                    foreach (TextDecoration decoration in inline.TextDecorations)
                    {
                        if (decoration.Location == TextDecorationLocation.Underline) flags |= Underline;
                        if (decoration.Location == TextDecorationLocation.Strikethrough) flags |= Strike;
                    }
                Span span = inline as Span;
                Run run = inline as Run;
                if (span != null) CaptureInlines(span.Inlines, marks, plain, flags);
                else if (inline is LineBreak) { plain.Append('\n'); marks.Add(new Mark { Kind = "br" }); }
                else if (run != null && !String.IsNullOrEmpty(run.Text))
                {
                    if (run.FontStyle == FontStyles.Italic) flags |= Italic;
                    if ((run.Style != null || run.ReadLocalValue(TextElement.FontSizeProperty) != DependencyProperty.UnsetValue) &&
                        run.FontSize > run.ContentStart.Paragraph.FontSize) flags |= Heading;
                    if (run.ReadLocalValue(TextElement.FontFamilyProperty) != DependencyProperty.UnsetValue && Mono.Equals(run.FontFamily)) flags |= Code;
                    Mark previous = marks[marks.Count - 1];
                    if (previous.Kind == null && previous.Flags == flags) previous.Count += run.Text.Length;
                    else marks.Add(new Mark { Count = run.Text.Length, Flags = flags });
                    plain.Append(run.Text);
                }
            }
        }

        internal static Paragraph OutlineHeading(string text)
        {
            var paragraph = new Paragraph();
            AddRun(paragraph, text, Bold | Heading);
            return paragraph;
        }

        static void AddRun(Paragraph p, string text, int flags)
        {
            if (text.Length == 0) return;
            Run run = new Run(text);
            if ((flags & Bold) != 0) run.FontWeight = FontWeights.Bold;
            if ((flags & Regular) != 0) run.FontWeight = FontWeights.Normal;
            if ((flags & Italic) != 0) run.FontStyle = FontStyles.Italic;
            if ((flags & Underline) != 0) run.TextDecorations = TextDecorations.Underline;
            if ((flags & Strike) != 0)
            {
                TextDecorationCollection decorations = run.TextDecorations == null ? new TextDecorationCollection() : run.TextDecorations.Clone();
                decorations.Add(TextDecorations.Strikethrough[0]); run.TextDecorations = decorations;
            }
            // A local dynamic property on Run gets a separate undo step for each slider tick.
            // Style setters let the theme change without editing the document or its history.
            if ((flags & (Heading | Code)) != 0)
            {
                var style = new Style(typeof(Run));
                if ((flags & Heading) != 0)
                    style.Setters.Add(new Setter(TextElement.FontSizeProperty, new DynamicResourceExtension("NoteHeadingSize")));
                if ((flags & Code) != 0)
                {
                    run.FontFamily = Mono;
                    style.Setters.Add(new Setter(TextElement.BackgroundProperty, new DynamicResourceExtension("NoteCodeBackground")));
                }
                run.Style = style;
            }
            p.Inlines.Add(run);
        }

        static FlowDocument ImportMarkdown(string source)
        {
            FlowDocument document = Document();
            FlowList list = null;
            foreach (MdLine line in MarkdownSyntax.Parse(source))
            {
                if (line.Fence) continue;
                Paragraph paragraph = new Paragraph();
                int number = 0;
                bool ordered = line.Number.Length > 0 && Int32.TryParse(line.Number.TrimEnd('.'), out number) && number > 0;
                if (line.Bullet || ordered)
                {
                    if (list == null || Numbered(list) != ordered || (ordered && number != list.StartIndex + list.ListItems.Count))
                    {
                        list = new FlowList { MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, StartIndex = ordered ? number : 1 };
                        document.Blocks.Add(list);
                    }
                    list.ListItems.Add(new ListItem(paragraph));
                }
                else { list = null; document.Blocks.Add(paragraph); }
                if (line.Code) { AddRun(paragraph, line.Raw, Code); continue; }
                if (line.Rule) { AddRun(paragraph, "────────────", 0); continue; }
                if (line.Task) AddRun(paragraph, line.Checked ? "☑ " : "☐ ", 0);
                int baseFlags = line.Heading > 0 ? Heading | Bold : line.Quote ? Italic : line.Checked ? Strike : 0;
                int start = !ordered && line.Number.Length > 0 ? 0 : line.Prefix;
                int[] styles = new int[line.Raw.Length];
                foreach (MdSpan span in line.Spans)
                {
                    int style = span.Kind == "bold" ? Bold : span.Kind == "italic" ? Italic : span.Kind == "bolditalic" ? Bold | Italic :
                        span.Kind == "strike" ? Strike : span.Kind == "code" ? Code : span.Kind == "link" ? Underline : Hidden;
                    // Preserve the target of a legacy link as visible, non-executable text after its label.
                    int count = style == Hidden && span.Length > 2 && line.Raw[span.Start] == ']' ? 1 : span.Length;
                    for (int i = span.Start; i < span.Start + count; i++) styles[i] |= style;
                }
                while (start < styles.Length)
                {
                    int end = start + 1;
                    while (end < styles.Length && styles[end] == styles[start]) end++;
                    if ((styles[start] & Hidden) == 0) AddRun(paragraph, line.Raw.Substring(start, end - start), baseFlags | styles[start]);
                    start = end;
                }
            }
            if (document.Blocks.Count == 0) document.Blocks.Add(new Paragraph());
            return document;
        }
    }
}
