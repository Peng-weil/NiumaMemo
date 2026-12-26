using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using FlowList = System.Windows.Documents.List;

namespace LightNote
{
    public static class QuickNoteTests
    {
        static void Layout(QuickNoteEditor view)
        {
            // Activate the native WPF text editor, including its undo manager, without showing a window.
            view.Measure(new Size(320, 210)); view.Arrange(new Rect(0, 0, 320, 210)); view.UpdateLayout();
        }

        public static void Run(Action<bool, string> check)
        {
            QuickNoteEditor view = new QuickNoteEditor();
            RichTextBox box = view.Input;
            int changes = 0; view.Edited += delegate { changes++; };
            string old = "## 会议记录\n**进度** 与 *计划*\n- 一\n- 二\n- [x] 已办\n[链接](https://example.com)\n`a+b`  \n";
            Note original = new Note { Markdown = old };
            view.LoadNote(original); Layout(view);
            view.ApplyAppearance(new Note { Theme = "dark", FontSize = 22 }); Layout(view);
            string rendered;
            NoteFormat.Write(box.Document, out rendered);
            check(changes == 0 && original.RichText == null && original.Markdown == old &&
                rendered == "会议记录\n进度 与 计划\n一\n二\n☑ 已办\n链接(https://example.com)\na+b  \n" &&
                box.Document.Blocks.OfType<FlowList>().Single().ListItems.Count == 2,
                "Legacy notes display formatted headings, lists and link targets without changing the source.");
            box.Selection.Text = "补记";
            check(original.RichText != null && original.Markdown == rendered + "补记" &&
                box.Undo() && original.RichText == null && original.Markdown == old,
                "Undo of the first edit restores the exact original Markdown, including trailing spaces.");

            Note note = new Note { Markdown = "" };
            view.LoadNote(note); Layout(view);
            string input = "**原样保留** 🌱\n第二行  \n\n";
            box.Selection.Text = input;
            string normal = note.RichText;
            int beforeFormat = changes;
            box.SelectAll(); EditingCommands.ToggleBold.Execute(null, box);
            check(changes > beforeFormat && note.Markdown == input && normal != note.RichText && box.Undo() &&
                note.RichText == normal && box.Redo() && note.RichText != normal,
                "Direct typing stays literal, and format-only edits support undo and redo.");

            box.SelectAll(); EditingCommands.ToggleNumbering.Execute(null, box);
            string numbered = note.RichText;
            view.LoadNote(new Note { Markdown = "另一条" }); Layout(view);
            bool separate = !box.CanUndo;
            view.LoadNote(note); Layout(view);
            FlowList list = box.Document.Blocks.FirstBlock as FlowList;
            string roundTrip = NoteFormat.Write(box.Document, out rendered);
            check(separate && list != null && NoteFormat.Numbered(list) && rendered == input && roundTrip == numbered &&
                ((Paragraph)list.ListItems.FirstListItem.Blocks.FirstBlock).Inlines.FirstInline.FontWeight == FontWeights.Bold,
                "Reopening a rich note retains numbered items, blank lines, bold and emoji without sharing undo history.");

            var aligned = new Note { Markdown = "标题\n正文 🌱\n", RichText =
                "1:[{\"k\":\"p\"},{\"f\":1,\"n\":2},{\"k\":\"p\"},{\"n\":5},{\"k\":\"p\"}]" };
            string previousFormat = aligned.RichText;
            view.LoadNote(aligned); Layout(view);
            box.CaretPosition = box.Document.Blocks.FirstBlock.ContentStart;
            EditingCommands.AlignCenter.Execute(null, box);
            check(aligned.RichText != previousFormat && box.Undo() && aligned.RichText == previousFormat && box.Redo(),
                "Centering a single paragraph in an older rich note supports undo back to the exact old record.");
            box.CaretPosition = box.Document.Blocks.FirstBlock.NextBlock.ContentStart;
            EditingCommands.AlignRight.Execute(null, box);
            var restored = ArchiveJson.Copy(ArchiveNote.Capture(aligned)).Build(null, new NoteStore());
            view.LoadNote(restored); Layout(view);
            view.ApplyAppearance(new Note { Theme = "dark", FontSize = 20 }); Layout(view);
            var lines = box.Document.Blocks.OfType<Paragraph>().ToArray();
            check(lines.Length == 3 && lines[0].TextAlignment == TextAlignment.Center && lines[1].TextAlignment == TextAlignment.Right &&
                lines[2].TextAlignment == TextAlignment.Left && lines[0].Inlines.FirstInline.FontWeight == FontWeights.Bold &&
                NoteFormat.Write(box.Document, out rendered) == aligned.RichText && rendered == "标题\n正文 🌱\n",
                "An archive round trip and font change retain independent paragraph alignment, emphasis and a final blank line.");
            var invalidAlignment = NoteFormat.Read("原文", "1:[{\"k\":\"p\",\"a\":99},{\"f\":1,\"n\":2}]");
            NoteFormat.Write(invalidAlignment, out rendered);
            check(rendered == "原文" && ((Paragraph)invalidAlignment.Blocks.FirstBlock).Inlines.FirstInline.FontWeight == FontWeights.Normal,
                "Invalid paragraph alignment safely falls back to readable plain text.");

            Note damaged = new Note { Markdown = "**保留内容**", RichText = "1:[{\"k\":\"p\"},{\"n\":2147483647}]" };
            int beforeOpen = changes;
            view.LoadNote(damaged); Layout(view);
            NoteFormat.Write(box.Document, out rendered);
            check(changes == beforeOpen && rendered == damaged.Markdown && damaged.RichText.Contains("2147483647"),
                "Invalid format ranges fall back to the original plain text without modifying the stored record.");

            var journal = new Note { Markdown = "", JournalDate = "2026-12-24" };
            view.LoadNote(journal); Layout(view);
            int beforeInsert = changes;
            view.InsertOutline(new[] { "进展", "  ", "跟进" });
            Paragraph[] outline = box.Document.Blocks.OfType<Paragraph>().ToArray();
            check(changes == beforeInsert + 1 && journal.Markdown == "进展\n\n跟进\n" && outline.Length == 4 &&
                outline[0].Inlines.FirstInline.FontWeight == FontWeights.Bold && outline[2].Inlines.FirstInline.FontWeight == FontWeights.Bold &&
                box.Selection.IsEmpty && box.CaretPosition.Paragraph == outline[1],
                "One outline edit inserts actual rich headings and puts the caret on the first empty body line.");
            box.Selection.Text = "已核对";
            check(journal.Markdown == "进展\n已核对\n跟进\n" && outline[1].Inlines.FirstInline.FontWeight == FontWeights.Normal &&
                box.Undo() && box.Undo() && journal.Markdown == "" && journal.RichText == null && box.Redo() && journal.Markdown == "进展\n\n跟进\n",
                "Typing below a heading uses normal body text and the whole outline can be undone or redone at once.");
            int beforeAppearance = changes;
            view.ApplyAppearance(new Note { FontSize = 21, Theme = "dark" }); Layout(view);
            check(changes == beforeAppearance && ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.FirstInline.FontSize > 21 &&
                box.Undo() && journal.Markdown == "" && box.Redo() && journal.Markdown == "进展\n\n跟进\n",
                "A theme and font-size change does not create extra undo steps for outline headings.");
            box.SelectAll(); EditingCommands.Delete.Execute(null, box);
            view.InsertOutline(new[] { "待确认" });
            check(journal.Markdown == "待确认\n" && box.Undo() && journal.Markdown == "",
                "An outline still works immediately after selecting and deleting the entire document.");

            Note existing = new Note { Markdown = "**保留原文**" };
            view.LoadNote(existing); Layout(view);
            Inline text = ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.FirstInline;
            box.Selection.Select(text.ContentStart, text.ContentStart.GetPositionAtOffset(2));
            view.InsertOutline(new[] { "补充" });
            check(existing.Markdown == "保留\n补充\n\n原文" &&
                ((Paragraph)box.Document.Blocks.LastBlock).Inlines.FirstInline.FontWeight == FontWeights.Bold &&
                box.Undo() && existing.Markdown == "**保留原文**" && existing.RichText == null,
                "Mid-paragraph insertion keeps selected text and both formatted halves, including on undo.");

            Note items = new Note { Markdown = "1. **整理** A\n2. 联系 B" };
            view.LoadNote(items); Layout(view);
            var convert = view.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<Button>())
                .Single(button => (button.Content as string) == "转为任务");
            string copied = null;
            view.DraftRequested += value => copied = value;
            bool disabled = !convert.IsEnabled;
            box.SelectAll();
            bool enabled = convert.IsEnabled;
            convert.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(disabled && enabled && copied == "整理 A\n联系 B" && items.Markdown == "1. **整理** A\n2. 联系 B" && items.RichText == null,
                "Copying a native numbered list to drafts omits synthetic numbering and leaves the source intact.");
            box.SelectAll(); view.InsertOutline(new[] { "记录" });
            check(box.Document.Blocks.FirstBlock is FlowList && box.Document.Blocks.Count == 3 && box.Undo() &&
                ((FlowList)box.Document.Blocks.FirstBlock).ListItems.Count == 2,
                "An outline at a list boundary sits outside the list and preserves numbering.");

            var pasteData = new DataObject();
            pasteData.SetData(DataFormats.Rtf, "unwanted rich payload");
            pasteData.SetData(DataFormats.UnicodeText, "前缀 1. 原样 🌱\r下一条\u2028末尾  ");
            var paste = new DataObjectPastingEventArgs(pasteData, false, DataFormats.Rtf);
            box.RaiseEvent(paste);
            check(paste.FormatToApply == DataFormats.UnicodeText && !paste.DataObject.GetDataPresent(DataFormats.Rtf) &&
                (string)paste.DataObject.GetData(DataFormats.UnicodeText) == "前缀 1. 原样 🌱\r\n下一条\r\n末尾  ",
                "Pasting keeps plain Unicode content, normalizes line boundaries and discards external rich formatting.");

            var appearance = new Note { Markdown = "内容", Bold = true };
            view.LoadNote(appearance); Layout(view);
            box.Selection.Text = "补充";
            appearance.Bold = false; view.ApplyAppearance(appearance);
            view.LoadNote(appearance); Layout(view);
            bool normalAfterReload = ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.FirstInline.FontWeight == FontWeights.Normal;
            appearance.Bold = true; view.ApplyAppearance(appearance);
            box.SelectAll(); EditingCommands.ToggleBold.Execute(null, box);
            view.LoadNote(appearance); Layout(view);
            check(normalAfterReload && box.FontWeight == FontWeights.Bold &&
                ((Paragraph)box.Document.Blocks.FirstBlock).Inlines.FirstInline.FontWeight == FontWeights.Normal,
                "Note-wide bold is reversible and an explicit local regular-weight override survives reopening.");
        }
    }
}
