using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.AccessCache;
using Windows.Storage.Pickers;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Text;
using Windows.UI.Core;
using Windows.System;
using Windows.UI.ApplicationSettings;

namespace Yumant
{
    public sealed partial class MainPage : Page
    {
        // На Surface RT каждый GetRange / GetRect / GetText через мост
        // RichEditBox стоит 20–50 мс. Значения ниже подобраны так, чтобы
        // hot path (набор текста) не делал этих вызовов вообще.
        private const int MaxBlockFormatWindow = 2048;       // ограниченное окно форматирования вокруг каретки
        private const int SmallDocumentThreshold = 500;     // порог синхронного форматирования
        private const int IncrementalMarkdownInterval = 180; // меньшая нагрузка на слабый ARM CPU
        private const int ScrollDebounceTypewriter = 120;     // мс, typewriter mode
        private const int ScrollDebounceNormal = 500;        // мс, обычный режим
        private const int SentenceFocusWindow = 4096;        // локальное окно вокруг каретки
        private const int MarkdownChunkSize = 2048;          // более короткое чтение/обработка
        private const int MarkdownMaxLinesPerTick = 4;       // ограничение UI-тика
        private const int MarkdownMaxCharsPerTick = 2048;    // ограничение UI-тика
        private const int MarkdownChunkOverlap = 128;         // защита Markdown-токенов на границе

        // Absolute start of the pre-existing sentence to the right of a newly
        // inserted unfinished sentence. Prevents Focus from absorbing that
        // neighbouring sentence until the caret moves into it.
        private int focusProtectedSuffixStart = -1;

        // ========== Ввод текста ==========
        private void EditorScrollViewer_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // Typewriter reading-scroll mode deliberately moves keyboard focus to
            // the outer ScrollViewer. Keep PageUp/PageDown as explicit page commands
            // in that state too; otherwise the ScrollViewer would only scroll the
            // current page and the user could not turn pages from the keyboard.
            if (!typewriterModeEnabled || !typewriterReadingScrollActive) return;

            bool controlPressed = (Window.Current.CoreWindow.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            bool shiftPressed = (Window.Current.CoreWindow.GetKeyState(VirtualKey.Shift) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            if (controlPressed || shiftPressed) return;

            if (e.Key != VirtualKey.PageUp && e.Key != VirtualKey.PageDown) return;
            int direction = e.Key == VirtualKey.PageUp ? -1 : 1;
            if (editorPaginationEnabled)
                NavigateEditorPage(direction);
            else
                ScrollContinuousDocumentByViewport(direction);
            e.Handled = true;
        }

        private void EditorTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            bool controlPressed = (Window.Current.CoreWindow.GetKeyState(VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
            bool shiftPressed = (Window.Current.CoreWindow.GetKeyState(VirtualKey.Shift) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;

            if (!controlPressed && !shiftPressed && (e.Key == VirtualKey.PageUp || e.Key == VirtualKey.PageDown))
            {
                int direction = e.Key == VirtualKey.PageUp ? -1 : 1;
                if (editorPaginationEnabled)
                    NavigateEditorPage(direction);
                else
                {
                    if (typewriterModeEnabled && !typewriterReadingScrollActive)
                        EnterTypewriterReadingScroll();
                    ScrollContinuousDocumentByViewport(direction);
                }
                e.Handled = true;
                return;
            }

            if (controlPressed && !shiftPressed && e.Key == VirtualKey.Home)
            {
                hasVirtualSelection = false;
                logicalCaretPosition = logicalSelectionAnchor = 0;
                LoadEditorWindowAround(0, 0, 0);
                e.Handled = true;
                return;
            }
            if (controlPressed && !shiftPressed && e.Key == VirtualKey.End)
            {
                hasVirtualSelection = false;
                logicalCaretPosition = logicalSelectionAnchor = documentModel.Length;
                LoadEditorWindowAround(documentModel.Length, documentModel.Length, 0);
                e.Handled = true;
                return;
            }
            if (controlPressed && !shiftPressed && e.Key == VirtualKey.A)
            {
                SelectWholeDocument();
                e.Handled = true;
                return;
            }
            if (hasVirtualSelection && controlPressed && !shiftPressed && e.Key == VirtualKey.C)
            {
                CopyVirtualSelection();
                e.Handled = true;
                return;
            }
            if (hasVirtualSelection && controlPressed && !shiftPressed && e.Key == VirtualKey.X)
            {
                CopyVirtualSelection();
                if (!isProjectReadingMode) ReplaceVirtualSelection(String.Empty);
                e.Handled = true;
                return;
            }
            if (hasVirtualSelection && controlPressed && !shiftPressed && e.Key == VirtualKey.V)
            {
                if (!isProjectReadingMode) PasteVirtualSelectionAsync();
                e.Handled = true;
                return;
            }
            if (hasVirtualSelection && (e.Key == VirtualKey.Back || e.Key == VirtualKey.Delete))
            {
                if (!isProjectReadingMode) ReplaceVirtualSelection(String.Empty);
                e.Handled = true;
                return;
            }
            if (hasVirtualSelection && (e.Key == VirtualKey.Left || e.Key == VirtualKey.Right ||
                e.Key == VirtualKey.Home || e.Key == VirtualKey.End || e.Key == VirtualKey.Up || e.Key == VirtualKey.Down))
            {
                int target = (e.Key == VirtualKey.Left || e.Key == VirtualKey.Home) ? virtualSelectionStart : virtualSelectionEnd;
                hasVirtualSelection = false;
                logicalCaretPosition = target;
                logicalSelectionAnchor = target;
                LoadEditorWindowAround(target, target, 0);
                e.Handled = true;
                return;
            }

            // In paged mode RichEditBox contains only the active page. Preserve
            // Backspace/Delete and arrow navigation across its logical boundaries.
            ITextRange edgeSelection = EditorTextBox.Document.Selection;
            if (!controlPressed && !shiftPressed && edgeSelection.StartPosition == edgeSelection.EndPosition)
            {
                int localCaret = edgeSelection.StartPosition;
                int absoluteCaret = editorWindowStart + localCaret;
                if (e.Key == VirtualKey.Back && localCaret == 0 && absoluteCaret > 0)
                {
                    virtualSelectionStart = absoluteCaret - 1;
                    virtualSelectionEnd = absoluteCaret;
                    hasVirtualSelection = true;
                    ReplaceVirtualSelection(String.Empty);
                    e.Handled = true;
                    return;
                }
                if (e.Key == VirtualKey.Delete && localCaret >= editorWindowLength && absoluteCaret < documentModel.Length)
                {
                    virtualSelectionStart = absoluteCaret;
                    virtualSelectionEnd = absoluteCaret + 1;
                    hasVirtualSelection = true;
                    ReplaceVirtualSelection(String.Empty);
                    e.Handled = true;
                    return;
                }
                if (e.Key == VirtualKey.Left && localCaret == 0 && absoluteCaret > 0)
                {
                    logicalCaretPosition = logicalSelectionAnchor = absoluteCaret - 1;
                    LoadEditorWindowAround(logicalCaretPosition, logicalSelectionAnchor, 0);
                    e.Handled = true;
                    return;
                }
                if (e.Key == VirtualKey.Right && localCaret >= editorWindowLength && absoluteCaret < documentModel.Length)
                {
                    logicalCaretPosition = logicalSelectionAnchor = absoluteCaret;
                    LoadEditorWindowAround(logicalCaretPosition, logicalSelectionAnchor, 0);
                    e.Handled = true;
                    return;
                }
            }

            if (controlPressed && !shiftPressed && e.Key == VirtualKey.Z)
            {
                UndoEditorEdit();
                e.Handled = true;
                return;
            }
            if ((controlPressed && !shiftPressed && e.Key == VirtualKey.Y) ||
                (controlPressed && shiftPressed && e.Key == VirtualKey.Z))
            {
                RedoEditorEdit();
                e.Handled = true;
                return;
            }

            // If the caret was left outside the active page while reading, reopen its
            // real logical position before editing.
            if (editorCaretDetached && IsEditingOrNavigationKey(e.Key))
                LoadEditorWindowAround(logicalCaretPosition, logicalSelectionAnchor, 0);

            CapturePendingEditBaseline(e.Key);

            if (e.Key != VirtualKey.Tab) return;
            hasPendingEdit = false;
            ITextRange selection = EditorTextBox.Document.Selection;
            int start = selection.StartPosition; int end = selection.EndPosition;
            if (start > end) { int t = start; start = end; end = t; }
            if (start == end)
            {
                selection.SetText(TextSetOptions.None, "    ");
                selection.SetRange(start + 4, start + 4);
                e.Handled = true;
                return;
            }

            ITextRange paragraphBlock = EditorTextBox.Document.GetRange(start, end);
            paragraphBlock.Expand(TextRangeUnit.Paragraph);
            int lineStart = paragraphBlock.StartPosition;
            int lineEnd = paragraphBlock.EndPosition;
            string block;
            paragraphBlock.GetText(TextGetOptions.None, out block);
            if (String.IsNullOrEmpty(block)) { e.Handled = true; return; }
            List<string> lineList = SplitMarkdownLines(block);
            string[] lines = lineList.ToArray();

            if (!shiftPressed)
            {
                string indented = String.Join("\r", lines.Select(x => "    " + x));
                EditorTextBox.Document.GetRange(lineStart, lineEnd).SetText(TextSetOptions.None, indented);
                EditorTextBox.Document.Selection.SetRange(start + 4, end + (lines.Length * 4));
            }
            else
            {
                int removed = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    int n = 0;
                    while (n < 4 && n < lines[i].Length && lines[i][n] == ' ') n++;
                    lines[i] = lines[i].Substring(n);
                    removed += n;
                }
                EditorTextBox.Document.GetRange(lineStart, lineEnd).SetText(TextSetOptions.None, String.Join("\r", lines));
                EditorTextBox.Document.Selection.SetRange(Math.Max(lineStart, start - Math.Min(4, removed)), Math.Max(lineStart, end - removed));
            }
            e.Handled = true;
        }

        private bool IsEditingOrNavigationKey(VirtualKey key)
        {
            return key == VirtualKey.Left || key == VirtualKey.Right || key == VirtualKey.Up || key == VirtualKey.Down ||
                   key == VirtualKey.Home || key == VirtualKey.End || key == VirtualKey.PageUp || key == VirtualKey.PageDown ||
                   key == VirtualKey.Back || key == VirtualKey.Delete || key == VirtualKey.Enter || key == VirtualKey.Tab ||
                   ((int)key >= (int)VirtualKey.A && (int)key <= (int)VirtualKey.Z) || ((int)key >= (int)VirtualKey.Number0 && (int)key <= (int)VirtualKey.Number9) ||
                   key == VirtualKey.Space || (int)key == 0xBD || (int)key == 0xDE;
        }

        private void CapturePendingEditBaseline(VirtualKey key)
        {
            if (EditorTextBox == null || isLoadingEditorWindow) return;
            ITextRange selection = EditorTextBox.Document.Selection;
            pendingOldSelectionStart = Math.Min(selection.StartPosition, selection.EndPosition);
            pendingOldSelectionEnd = Math.Max(selection.StartPosition, selection.EndPosition);
            pendingOldCaret = selection.StartPosition;
            pendingEditKey = key;
            hasPendingEdit = true;
        }

        private void EditorTextBox_KeyUp(object sender, KeyRoutedEventArgs e)
        {
            // TextChanged normally fires before KeyUp. Keep pendingEditKey until
            // TextChanged consumes it so Smart Punctuation also works with delayed input.
            hasPendingEdit = false;
        }

        private void LoadEditorWindowAround(int absoluteCaret, int absoluteAnchor, double scrollRatio)
        {
            if (documentModel == null || EditorTextBox == null) return;
            absoluteCaret = Math.Max(0, Math.Min(documentModel.Length, absoluteCaret));
            absoluteAnchor = Math.Max(0, Math.Min(documentModel.Length, absoluteAnchor));
            if (!editorPaginationEnabled)
            {
                // Continuous mode always loads the entire logical document.
                // No rolling window, index, or scroll-triggered document rebasing.
                LoadEditorWindowAtStart(0, absoluteCaret, absoluteAnchor, scrollRatio);
                return;
            }

            if (absoluteCaret < 0) absoluteCaret = 0;
            if (absoluteCaret > documentModel.Length) absoluteCaret = documentModel.Length;
            if (editorPageIndexReady && editorPageStarts != null && editorPageStarts.Count > 0)
            {
                int page = FindEditorPageIndex(absoluteCaret);
                LoadEditorWindowAtStart(editorPageStarts[page], absoluteCaret, absoluteAnchor, scrollRatio);
                return;
            }

            // Temporary bounded bootstrap only while a paged-mode index is built.
            int low = Math.Min(absoluteCaret, absoluteAnchor);
            int high = Math.Max(absoluteCaret, absoluteAnchor);
            int desiredStart = high - low < PageBootstrapWindowCharacters
                ? Math.Max(0, low - PageBootstrapWindowCharacters / 4)
                : Math.Max(0, absoluteCaret - PageBootstrapWindowCharacters / 2);
            int lineStart = documentModel.FindLineStartAtOrBefore(desiredStart);
            int start = high - lineStart <= PageBootstrapWindowCharacters
                ? lineStart
                : Math.Max(0, high - PageBootstrapWindowCharacters);
            if (absoluteCaret - start > PageBootstrapWindowCharacters || absoluteAnchor - start > PageBootstrapWindowCharacters)
                start = Math.Max(0, absoluteCaret - PageBootstrapWindowCharacters / 2);
            LoadEditorWindowAtStart(start, absoluteCaret, absoluteAnchor, scrollRatio);
        }

        private void LoadEditorWindowAtStart(int start, int absoluteCaret, int absoluteAnchor, double scrollRatio)
        {
            LoadEditorWindowAtStart(start, absoluteCaret, absoluteAnchor, scrollRatio, true);
        }

        private void LoadEditorWindowAtStart(int start, int absoluteCaret, int absoluteAnchor, double scrollRatio, bool scheduleCaretScroll)
        {
            if (EditorTextBox == null || documentModel == null || isLoadingEditorWindow) return;
            if (start < 0) start = 0;
            if (start > documentModel.Length) start = documentModel.Length;
            absoluteCaret = Math.Max(0, Math.Min(documentModel.Length, absoluteCaret));
            absoluteAnchor = Math.Max(0, Math.Min(documentModel.Length, absoluteAnchor));

            int pageToLoad = -1;
            int length;
            if (editorPaginationEnabled && editorPageIndexReady && editorPageStarts != null && editorPageStarts.Count > 0)
            {
                pageToLoad = FindEditorPageIndex(absoluteCaret);
                start = editorPageStarts[pageToLoad];
                int pageEnd = GetEditorPageEnd(pageToLoad);
                // Page boundaries are offsets only. The exact original substring
                // is displayed; no newline or separator is inserted into the model.
                length = Math.Max(0, pageEnd - start);
            }
            else if (!editorPaginationEnabled)
            {
                start = 0;
                length = documentModel.Length;
            }
            else
            {
                // Only paged mode may temporarily show a bootstrap window while
                // the background page index is being generated.
                length = Math.Min(PageBootstrapWindowCharacters, documentModel.Length - start);
            }

            string windowText = documentModel.GetText(start, length);
            bool oldRestoring = isRestoringDocument;
            bool wasReadOnly = EditorTextBox.IsReadOnly;
            bool loadSucceeded = false;
            isRestoringDocument = true;
            isLoadingEditorWindow = true;
            isRebasingEditorWindow = true;
            try
            {
                StopIncrementalMarkdownFormatting();

                // RichEditBox.Document.SetText returns E_ACCESSDENIED while the
                // project's Reading Mode is active. Unlock only for this synchronous
                // page replacement; always restore the exact prior state in finally.
                if (wasReadOnly)
                    EditorTextBox.IsReadOnly = false;

                EditorTextBox.Document.SetText(TextSetOptions.None, windowText);

                int loadedLength = windowText.Length;
                int localCaret = absoluteCaret - start;
                int localAnchor = absoluteAnchor - start;
                bool selectionFits = localCaret >= 0 && localCaret <= loadedLength &&
                                     localAnchor >= 0 && localAnchor <= loadedLength;
                editorCaretDetached = !selectionFits;
                if (!selectionFits) localCaret = localAnchor = 0;
                EditorTextBox.Document.Selection.SetRange(localAnchor, localCaret);

                // A page/window swap can itself change the ScrollViewer extent.
                // Complete that layout while the load is guarded, then record the
                // resulting offset so it is not mistaken for a user scroll.
                if (EditorScrollViewer != null)
                {
                    EditorScrollViewer.UpdateLayout();
                    typewriterProgrammaticOffset = EditorScrollViewer.VerticalOffset;
                    lastEditorScrollOffset = EditorScrollViewer.VerticalOffset;
                }

                // Commit the logical window state only after SetText and SetRange
                // have both succeeded, so a failed swap cannot desynchronise dots,
                // caret coordinates and the visible text.
                editorWindowStart = start;
                editorWindowLength = loadedLength;
                lastEditorScrollOffset = EditorScrollViewer != null ? EditorScrollViewer.VerticalOffset : Double.NaN;
                logicalCaretPosition = Math.Max(0, Math.Min(documentModel.Length, absoluteCaret));
                logicalSelectionAnchor = Math.Max(0, Math.Min(documentModel.Length, absoluteAnchor));
                currentEditorPageIndex = pageToLoad >= 0 ? pageToLoad : FindEditorPageIndex(logicalCaretPosition);
                lastCaretPos = localCaret;
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                hasPendingEdit = false;
                pendingEditKey = VirtualKey.None;
                loadSucceeded = true;
            }
            catch (UnauthorizedAccessException)
            {
                // Never let a rejected page swap escape as an unhandled exception.
                if (StatusText != null)
                    StatusText.Text = YumantLocalization.T("Не удалось переключить страницу. Повторите переход.");
            }
            catch (Exception)
            {
                // RichEditBox can reject a swap during a transient layout/selection
                // transition. Preserve the current logical document and keep the
                // application alive rather than allowing a scroll callback to crash it.
                if (StatusText != null)
                    StatusText.Text = YumantLocalization.T("Не удалось обновить отображение страницы.");
            }
            finally
            {
                if (wasReadOnly && EditorTextBox != null)
                    EditorTextBox.IsReadOnly = true;
                isLoadingEditorWindow = false;
                isRebasingEditorWindow = false;
                isRestoringDocument = oldRestoring;
            }

            if (!loadSucceeded) return;

            UpdatePageDots();
            AttachEditorScrollViewerForVirtualization();
            bool oldSuppressCaretAutoScroll = suppressCaretAutoScroll;
            suppressCaretAutoScroll = !scheduleCaretScroll;
            try
            {
                ReformatMarkdownDocument();
                if (sentenceFocusEnabled)
                {
                    sentenceFocusTimer.Stop();
                    UpdateSentenceFocus();
                }
            }
            finally
            {
                suppressCaretAutoScroll = oldSuppressCaretAutoScroll;
            }
            // Explicit PageDown/swipe navigation starts at the top of the next
            // page; PageUp opens the actual bottom of the previous page. The
            // viewport is restored without changing or adding source characters.
            bool restorePageViewport = editorPaginationEnabled && pageToLoad >= 0;
            if ((scrollRatio > 0 || restorePageViewport) && editorScrollViewerForVirtualization != null)
            {
                // A forward page turn must show the first viewport of the next
                // page; a backward turn must show the actual last viewport of the
                // previous page. Preserve intermediate positions for page-dot jumps.
                double ratio = Math.Max(0, Math.Min(1.0, scrollRatio));
#pragma warning disable 4014 // Deliberately fire-and-forget: preserve existing UI timing.
                Window.Current.Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
                {
                    if (editorScrollViewerForVirtualization != null)
                    {
                        isRebasingEditorWindow = true;
                        double targetOffset = editorScrollViewerForVirtualization.ScrollableHeight * ratio;
                        typewriterProgrammaticOffset = targetOffset;
                        editorScrollViewerForVirtualization.ChangeView(null, targetOffset, null, true);
                        isRebasingEditorWindow = false;
                    }
                });
#pragma warning restore 4014
            }
            if (scheduleCaretScroll)
                ScheduleTypewriterScroll();
            else if (scrollDebounceTimer != null)
                scrollDebounceTimer.Stop();
        }

        private void RebaseEditorWindow(int direction, double oldRatio)
        {
            // Kept for source compatibility with older call sites. The document is
            // no longer windowed in continuous mode, so rebasing is intentionally disabled.
        }

        private void RebaseEditorWindow(int direction, double oldRatio, bool triggeredByUserScroll)
        {
            // No-op: continuous mode is a single full RichEditBox document.
        }

        private void MaybeRebaseForCaret()
        {
            // No-op: the complete text is loaded when pagination is disabled.
        }

        private void ScrollContinuousDocumentByViewport(int direction)
        {
            if (EditorScrollViewer == null || direction == 0) return;
            double viewport = EditorScrollViewer.ViewportHeight;
            if (viewport <= 0) viewport = EditorContainer != null ? EditorContainer.ActualHeight : 600;
            double target = EditorScrollViewer.VerticalOffset + (direction * Math.Max(120, viewport * 0.85));
            if (target < 0) target = 0;
            if (target > EditorScrollViewer.ScrollableHeight) target = EditorScrollViewer.ScrollableHeight;
            typewriterProgrammaticOffset = Double.NaN;
            EditorScrollViewer.ChangeView(null, target, null, false);
        }

        private void AdjustPreviousSentenceRangeForEdit(int editStart, string removedText, string insertedText)
        {
            if (previousSentenceStart < 0 || previousSentenceLength <= 0) return;

            int focusStart = editorWindowStart + previousSentenceStart;
            int focusEnd = focusStart + previousSentenceLength;
            int removedLength = removedText == null ? 0 : removedText.Length;
            int insertedLength = insertedText == null ? 0 : insertedText.Length;
            int editEnd = editStart + removedLength;
            int delta = insertedLength - removedLength;
            int newStart = focusStart;
            int newEnd = focusEnd;

            bool forceSentenceRescan = false;
            if (removedLength == 0)
            {
                if (editStart < focusStart)
                {
                    newStart += insertedLength;
                    newEnd += insertedLength;
                }
                else if (editStart < focusEnd)
                {
                    // A normal insertion inside the active sentence inherits its
                    // focus formatting; just extend the tracked range.
                    newEnd += insertedLength;
                }
                else if (editStart == focusEnd)
                {
                    // The sentence range ends immediately after its punctuation.
                    // Do not absorb the next word into the previous sentence. Spaces
                    // after the terminator remain outside the range; the first typed
                    // character of the next sentence will trigger one whole-sentence
                    // recalculation, not a per-character repaint.
                    if (IsFocusedSentenceTerminatedAt(focusEnd))
                        forceSentenceRescan = true;
                    else
                        newEnd += insertedLength;
                }
                else
                {
                    // The caret has moved beyond the focused sentence (for example,
                    // past the space after a period). Re-evaluate the sentence now.
                    forceSentenceRescan = true;
                }
            }
            else if (editEnd <= focusStart)
            {
                newStart += delta;
                newEnd += delta;
            }
            else if (editStart < focusEnd)
            {
                // The edit intersects the focused sentence. Keep the unaffected
                // part and include replacement text in the sentence's new range.
                if (editStart < focusStart) newStart = editStart;
                newEnd = focusEnd + delta;
                if (editEnd > focusEnd) newEnd = editStart + insertedLength;
            }

            if (newEnd <= newStart)
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            newStart -= editorWindowStart;
            newEnd -= editorWindowStart;
            if (newStart < 0 || newEnd > editorWindowLength)
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            previousSentenceStart = newStart;
            previousSentenceLength = newEnd - newStart;
            // Normal one-character edits inside a sentence inherit its current
            // formatting. Large paste/replace operations, punctuation and paragraph
            // boundaries are recalculated once as complete sentences.
            bool complexEdit = removedLength > 2 || insertedLength > 2;
            previousSentenceVersion = forceSentenceRescan || complexEdit ||
                                      ContainsSentenceBoundaryChange(removedText) ||
                                      ContainsSentenceBoundaryChange(insertedText)
                ? -1 : editVersion + 1;
        }

        private void UpdateSentenceFocusProtectedSuffix(int editStart, string removedText, string insertedText)
        {
            if (!sentenceFocusEnabled || documentModel == null)
            {
                focusProtectedSuffixStart = -1;
                return;
            }

            int removedLength = removedText == null ? 0 : removedText.Length;
            int insertedLength = insertedText == null ? 0 : insertedText.Length;
            int editEnd = editStart + removedLength;
            int delta = insertedLength - removedLength;

            // Keep the original right-hand sentence anchored while the user types
            // immediately before it. Edits inside that original sentence cancel
            // the anchor; edits before it move the anchor by the exact text delta.
            if (focusProtectedSuffixStart >= 0)
            {
                if (editStart < focusProtectedSuffixStart && editEnd <= focusProtectedSuffixStart)
                    focusProtectedSuffixStart += delta;
                else if (editStart == focusProtectedSuffixStart && removedLength == 0)
                    focusProtectedSuffixStart += insertedLength;
                else
                    focusProtectedSuffixStart = -1;
            }

            if (focusProtectedSuffixStart >= 0 || insertedLength <= 0 ||
                String.IsNullOrWhiteSpace(insertedText)) return;

            // A new unfinished sentence is being inserted after a sentence-ending
            // mark and before an already existing capitalized sentence. Remember
            // the exact start of that old suffix rather than guessing from casing
            // on every keystroke. This also works when the new text has no final dot.
            if (!HasSentenceTerminatorBeforePosition(editStart)) return;

            int suffixStart = editStart + insertedLength;
            if (LooksLikeExistingSentenceAt(suffixStart))
                focusProtectedSuffixStart = suffixStart;
        }

        private bool HasSentenceTerminatorBeforePosition(int position)
        {
            if (position <= 0 || documentModel == null) return false;
            int readStart = Math.Max(0, position - 32);
            string left = documentModel.GetText(readStart, position - readStart);
            int p = left.Length - 1;
            while (p >= 0 && (Char.IsWhiteSpace(left[p]) || IsSentenceClosingCharacter(left[p]))) p--;
            return p >= 0 && IsSentenceTerminator(left[p]);
        }

        private bool LooksLikeExistingSentenceAt(int position)
        {
            if (documentModel == null || position < 0 || position >= documentModel.Length) return false;
            int length = Math.Min(48, documentModel.Length - position);
            string right = documentModel.GetText(position, length);
            int p = 0;
            while (p < right.Length && Char.IsWhiteSpace(right[p])) p++;
            // Allow opening quotation marks before the first letter.
            while (p < right.Length && (right[p] == '«' || right[p] == '“' || right[p] == '\"' ||
                   right[p] == '\'' || right[p] == '(' || right[p] == '[')) p++;
            return p < right.Length && Char.IsUpper(right[p]);
        }

        private bool IsFocusedSentenceTerminatedAt(int absoluteFocusEnd)
        {
            int focusStart = editorWindowStart + Math.Max(0, previousSentenceStart);
            int readStart = Math.Max(focusStart, absoluteFocusEnd - 8);
            if (absoluteFocusEnd <= readStart) return false;
            string tail = documentModel.GetText(readStart, absoluteFocusEnd - readStart);
            int p = tail.Length - 1;
            while (p >= 0 && IsSentenceClosingCharacter(tail[p])) p--;
            return p >= 0 && IsSentenceTerminator(tail[p]);
        }

        private static bool ContainsSentenceBoundaryChange(string value)
        {
            if (String.IsNullOrEmpty(value)) return false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '\r' || c == '\n' || IsSentenceTerminator(c)) return true;
            }
            return false;
        }

        private void RecordEditorEdit(int start, string removedText, string insertedText)
        {
            removedText = removedText ?? String.Empty;
            insertedText = insertedText ?? String.Empty;
            if (String.Equals(removedText, insertedText, StringComparison.Ordinal)) return;

            AdjustPreviousSentenceRangeForEdit(start, removedText, insertedText);
            UpdateSentenceFocusProtectedSuffix(start, removedText, insertedText);
            AdjustEditorPageIndexForEdit(start, removedText, insertedText);
            // The document model has already been changed by every caller of this
            // method. Update the cached count from the edit boundary only (1 char
            // on each side), so the goal text and progress bar move immediately.
            ApplyWordCountDeltaForEdit(start, removedText, insertedText, !isApplyingSmartPunctuation);
            long now = DateTime.UtcNow.Ticks;
            if (undoHistory.Count > 0)
            {
                EditorEditOperation previous = undoHistory[undoHistory.Count - 1];
                bool recent = now - previous.TimestampTicks < TimeSpan.FromMilliseconds(750).Ticks;
                if (recent && previous.RemovedText.Length == 0 && removedText.Length == 0 &&
                    start == previous.Start + previous.InsertedText.Length)
                {
                    previous.InsertedText += insertedText;
                    previous.TimestampTicks = now;
                    redoHistory.Clear();
                    return;
                }
                if (recent && previous.InsertedText.Length == 0 && insertedText.Length == 0)
                {
                    if (start + removedText.Length == previous.Start) // Backspace sequence
                    {
                        previous.Start = start;
                        previous.RemovedText = removedText + previous.RemovedText;
                        previous.TimestampTicks = now;
                        redoHistory.Clear();
                        return;
                    }
                    if (start == previous.Start) // Delete sequence
                    {
                        previous.RemovedText += removedText;
                        previous.TimestampTicks = now;
                        redoHistory.Clear();
                        return;
                    }
                }
            }

            undoHistory.Add(new EditorEditOperation { Start = start, RemovedText = removedText, InsertedText = insertedText, TimestampTicks = now });
            if (undoHistory.Count > MaxUndoHistory) undoHistory.RemoveAt(0);
            redoHistory.Clear();
        }

        private void UndoEditorEdit()
        {
            if (undoHistory.Count == 0) return;
            focusProtectedSuffixStart = -1;
            EditorEditOperation operation = undoHistory[undoHistory.Count - 1];
            undoHistory.RemoveAt(undoHistory.Count - 1);
            documentModel.Replace(operation.Start, operation.InsertedText.Length, operation.RemovedText);
            AdjustEditorPageIndexForEdit(operation.Start, operation.InsertedText, operation.RemovedText);
            ApplyWordCountDeltaForEdit(operation.Start, operation.InsertedText, operation.RemovedText, true);
            redoHistory.Add(operation);
            logicalCaretPosition = operation.Start + operation.RemovedText.Length;
            logicalSelectionAnchor = logicalCaretPosition;
            editorCaretDetached = false;
            ScheduleAutoSave();
            LoadEditorWindowAround(logicalCaretPosition, logicalSelectionAnchor, 0);
            UpdateWordCount();
            ScheduleOutlineUpdate();
        }

        private void RedoEditorEdit()
        {
            if (redoHistory.Count == 0) return;
            focusProtectedSuffixStart = -1;
            EditorEditOperation operation = redoHistory[redoHistory.Count - 1];
            redoHistory.RemoveAt(redoHistory.Count - 1);
            documentModel.Replace(operation.Start, operation.RemovedText.Length, operation.InsertedText);
            AdjustEditorPageIndexForEdit(operation.Start, operation.RemovedText, operation.InsertedText);
            ApplyWordCountDeltaForEdit(operation.Start, operation.RemovedText, operation.InsertedText, true);
            undoHistory.Add(operation);
            logicalCaretPosition = operation.Start + operation.InsertedText.Length;
            logicalSelectionAnchor = logicalCaretPosition;
            editorCaretDetached = false;
            ScheduleAutoSave();
            LoadEditorWindowAround(logicalCaretPosition, logicalSelectionAnchor, 0);
            UpdateWordCount();
            ScheduleOutlineUpdate();
        }

        private bool SyncEditorChangeFromPendingInput(int newCaret)
        {
            if (!hasPendingEdit || editorWindowLength <= 0) return false;
            int oldStart = pendingOldSelectionStart;
            int oldEnd = pendingOldSelectionEnd;
            int delta;
            if (oldStart == oldEnd && pendingEditKey == VirtualKey.Back)
            {
                oldStart = Math.Max(0, pendingOldCaret - 1);
                oldEnd = pendingOldCaret;
                delta = -1;
            }
            else if (oldStart == oldEnd && pendingEditKey == VirtualKey.Delete)
            {
                oldStart = pendingOldCaret;
                oldEnd = Math.Min(editorWindowLength, pendingOldCaret + 1);
                delta = -1;
            }
            else
            {
                delta = (newCaret - oldStart) - (oldEnd - oldStart);
            }

            if (oldStart < 0 || oldEnd < oldStart || oldEnd > editorWindowLength ||
                Math.Abs((long)delta) > Math.Max(65536L, (long)documentModel.Length + 1L) ||
                editorWindowStart + oldEnd > documentModel.Length) return false;

            const int context = 24;
            int readStart = Math.Max(0, oldStart - context);
            int oldReadEnd = Math.Min(editorWindowLength, oldEnd + context);
            int newReadEnd = oldReadEnd + delta;
            if (newReadEnd < readStart || newReadEnd > editorWindowLength + delta) return false;

            string oldText = documentModel.GetText(editorWindowStart + readStart, oldReadEnd - readStart);
            string newText;
            try
            {
                ITextRange changedRange = EditorTextBox.Document.GetRange(readStart, newReadEnd);
                changedRange.GetText(TextGetOptions.None, out newText);
            }
            catch { return false; }
            if (newText == null) newText = String.Empty;
            if (newText.Length != oldText.Length + delta) return false;

            int prefix = 0;
            int common = Math.Min(oldText.Length, newText.Length);
            while (prefix < common && oldText[prefix] == newText[prefix]) prefix++;
            int suffix = 0;
            while (suffix < oldText.Length - prefix && suffix < newText.Length - prefix &&
                   oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;

            string removed = oldText.Substring(prefix, oldText.Length - prefix - suffix);
            string inserted = newText.Substring(prefix, newText.Length - prefix - suffix);
            if (removed.Length == 0 && inserted.Length == 0) return false;
            int absoluteStart = editorWindowStart + readStart + prefix;
            documentModel.Replace(absoluteStart, removed.Length, inserted);
            RecordEditorEdit(absoluteStart, removed, inserted);
            editorWindowLength += inserted.Length - removed.Length;
            return true;
        }

        private bool SyncWholeEditorWindowFallback()
        {
            // Large continuous documents must not be copied and diffed as one
            // string for a fallback input event. Keep the local splice for them;
            // for small documents the complete fallback remains simpler and safer
            // for unusual IME and multi-range replacements.
            if (editorWindowLength > 32768 && TrySyncLocalFallback()) return true;

            string currentText;
            try { EditorTextBox.Document.GetText(TextGetOptions.None, out currentText); }
            catch { return false; }
            if (currentText == null) currentText = String.Empty;
            string oldText = documentModel.GetText(editorWindowStart, editorWindowLength);
            if (String.Equals(oldText, currentText, StringComparison.Ordinal)) return false;
            int prefix = 0;
            int common = Math.Min(oldText.Length, currentText.Length);
            while (prefix < common && oldText[prefix] == currentText[prefix]) prefix++;
            int suffix = 0;
            while (suffix < oldText.Length - prefix && suffix < currentText.Length - prefix &&
                   oldText[oldText.Length - 1 - suffix] == currentText[currentText.Length - 1 - suffix]) suffix++;
            string removed = oldText.Substring(prefix, oldText.Length - prefix - suffix);
            string inserted = currentText.Substring(prefix, currentText.Length - prefix - suffix);
            int absoluteStart = editorWindowStart + prefix;
            documentModel.Replace(absoluteStart, removed.Length, inserted);
            RecordEditorEdit(absoluteStart, removed, inserted);
            editorWindowLength = currentText.Length;
            return true;
        }

        private bool TrySyncLocalFallback()
        {
            if (EditorTextBox == null || documentModel == null) return false;

            int oldCaret = Math.Max(0, Math.Min(editorWindowLength, logicalCaretPosition - editorWindowStart));
            int oldAnchor = Math.Max(0, Math.Min(editorWindowLength, logicalSelectionAnchor - editorWindowStart));
            int newCaret;
            try { newCaret = EditorTextBox.Document.Selection.StartPosition; }
            catch { return false; }

            int oldStart = Math.Min(oldCaret, oldAnchor);
            int oldEnd = Math.Max(oldCaret, oldAnchor);
            int predictedDelta = (newCaret - oldStart) - (oldEnd - oldStart);
            if (Math.Abs((long)predictedDelta) > 2048) return false;

            const int context = 96;
            int readStart = Math.Max(0, oldStart - context);
            int oldReadEnd = Math.Min(editorWindowLength, oldEnd + context);
            int newReadEnd = oldReadEnd + predictedDelta;
            if (newReadEnd < readStart || newReadEnd > editorWindowLength + predictedDelta) return false;

            string oldText = documentModel.GetText(editorWindowStart + readStart, oldReadEnd - readStart);
            string newText;
            try
            {
                EditorTextBox.Document.GetRange(readStart, newReadEnd).GetText(TextGetOptions.None, out newText);
            }
            catch { return false; }
            if (newText == null || String.Equals(oldText, newText, StringComparison.Ordinal)) return false;

            int prefix = 0;
            int common = Math.Min(oldText.Length, newText.Length);
            while (prefix < common && oldText[prefix] == newText[prefix]) prefix++;
            int suffix = 0;
            while (suffix < oldText.Length - prefix && suffix < newText.Length - prefix &&
                   oldText[oldText.Length - 1 - suffix] == newText[newText.Length - 1 - suffix]) suffix++;

            string removed = oldText.Substring(prefix, oldText.Length - prefix - suffix);
            string inserted = newText.Substring(prefix, newText.Length - prefix - suffix);
            if (removed.Length == 0 && inserted.Length == 0) return false;
            int absoluteStart = editorWindowStart + readStart + prefix;
            documentModel.Replace(absoluteStart, removed.Length, inserted);
            RecordEditorEdit(absoluteStart, removed, inserted);
            editorWindowLength += inserted.Length - removed.Length;
            return true;
        }

        private void ToggleMarkdownWrapper(string marker)
        {
            ITextRange selection = EditorTextBox.Document.Selection;
            int start = selection.StartPosition; int end = selection.EndPosition;
            if (start > end) { int swap = start; start = end; end = swap; }
            string selected = String.Empty;
            EditorTextBox.Document.GetRange(start, end).GetText(TextGetOptions.None, out selected);
            string replacement;
            int innerStart;
            if (String.IsNullOrEmpty(selected))
            {
                replacement = marker + marker; innerStart = start + marker.Length;
                EditorTextBox.Document.GetRange(start, end).SetText(TextSetOptions.None, replacement);
                EditorTextBox.Document.Selection.SetRange(innerStart, innerStart);
            }
            else if (selected.StartsWith(marker, StringComparison.Ordinal) && selected.EndsWith(marker, StringComparison.Ordinal) && selected.Length >= marker.Length * 2)
            {
                replacement = selected.Substring(marker.Length, selected.Length - marker.Length * 2);
                EditorTextBox.Document.GetRange(start, end).SetText(TextSetOptions.None, replacement);
                EditorTextBox.Document.Selection.SetRange(start, start + replacement.Length);
            }
            else
            {
                replacement = marker + selected + marker;
                EditorTextBox.Document.GetRange(start, end).SetText(TextSetOptions.None, replacement);
                innerStart = start + marker.Length;
                EditorTextBox.Document.Selection.SetRange(innerStart, innerStart + selected.Length);
            }
            markdownTimer.Stop(); markdownTimer.Start();
            ScheduleAutoSave();
        }

        private void SetMarkdownHeading(int level)
        {
            if (level < 1 || level > 6) return;
            ITextRange selection = EditorTextBox.Document.Selection;
            int start = Math.Min(selection.StartPosition, selection.EndPosition);
            int end = Math.Max(selection.StartPosition, selection.EndPosition);
            ITextRange lineRange = EditorTextBox.Document.GetRange(start, end);
            lineRange.Expand(TextRangeUnit.Paragraph);
            int lineStart = lineRange.StartPosition;
            int lineEnd = lineRange.EndPosition;
            string line;
            lineRange.GetText(TextGetOptions.None, out line);
            if (line == null) line = String.Empty;
            int headingPrefixLength = GetMarkdownHeadingPrefixLength(line);
            string body = headingPrefixLength > 0 ? line.Substring(headingPrefixLength) : line;
            string prefix = new String('#', level) + " ";
            string replacement = prefix + body;
            EditorTextBox.Document.GetRange(lineStart, lineEnd).SetText(TextSetOptions.None, replacement);
            int caret = Math.Min(lineStart + prefix.Length, lineStart + replacement.Length);
            EditorTextBox.Document.Selection.SetRange(caret, caret);
            markdownTimer.Stop(); markdownTimer.Start();
            ScheduleAutoSave();
        }

        private void EditorTextBox_GotFocus(object sender, RoutedEventArgs e) { }

        private void EditorTextBox_Tapped(object sender, TappedRoutedEventArgs e)
        {
            // A click/tap on a line is the explicit action that leaves reading-scroll
            // state. RichEditBox has already placed its native caret at the hit point.
            if (typewriterModeEnabled && typewriterReadingScrollActive)
            {
                typewriterReadingScrollActive = false;
                if (EditorScrollViewer != null) EditorScrollViewer.IsTabStop = false;
                if (EditorTextBox != null) EditorTextBox.Focus(FocusState.Pointer);

                // Read the caret placed by RichEditBox hit-testing so the page dot,
                // virtual document position and Typewriter centering all use the line
                // that was actually clicked, not the position from before scrolling.
                try
                {
                    ITextRange selection = EditorTextBox.Document.Selection;
                    int localCaret = selection.StartPosition;
                    int localAnchor = selection.EndPosition;
                    if (localCaret >= 0 && localCaret <= editorWindowLength &&
                        localAnchor >= 0 && localAnchor <= editorWindowLength)
                    {
                        editorCaretDetached = false;
                        logicalCaretPosition = editorWindowStart + localCaret;
                        logicalSelectionAnchor = editorWindowStart + localAnchor;
                        lastCaretPos = localCaret;
                        if (editorPaginationEnabled && editorPageIndexReady)
                        {
                            currentEditorPageIndex = FindEditorPageIndex(logicalCaretPosition);
                            UpdatePageDots();
                        }
                    }
                }
                catch { }

                if (EditorScrollViewer != null)
                    typewriterProgrammaticOffset = EditorScrollViewer.VerticalOffset;
                ScheduleTypewriterScroll();
            }
        }

        private void EnterTypewriterReadingScroll()
        {
            if (!typewriterModeEnabled || typewriterReadingScrollActive) return;
            typewriterReadingScrollActive = true;
            typewriterProgrammaticOffset = Double.NaN;
            if (scrollDebounceTimer != null) scrollDebounceTimer.Stop();

            // Removing keyboard focus hides the caret without changing the document,
            // selection, edit history or the Typewriter toggle state. The ScrollViewer
            // still receives the unhandled wheel/touch gesture and scrolls normally.
            if (EditorScrollViewer != null)
            {
                EditorScrollViewer.IsTabStop = true;
                EditorScrollViewer.Focus(FocusState.Programmatic);
            }
        }

        private void WordCountTimer_Tick(object sender, object e) { wordCountTimer.Stop(); UpdateWordCount(); }

        private void EditorTextBox_SelectionChanged(object sender, RoutedEventArgs e)
        {
            if (isApplyingMarkdown || isUpdatingFocus || isLoadingEditorWindow || isSyncingEditorChange) return;
            ITextRange selection = EditorTextBox.Document.Selection;
            if (hasVirtualSelection)
            {
                bool stillWholeWindow = selection.StartPosition == 0 && selection.EndPosition == editorWindowLength;
                if (hasPendingEdit || stillWholeWindow) return;
                hasVirtualSelection = false;
            }
            if (selection.StartPosition >= 0 && selection.StartPosition <= editorWindowLength &&
                selection.EndPosition >= 0 && selection.EndPosition <= editorWindowLength)
            {
                editorCaretDetached = false;
                logicalCaretPosition = editorWindowStart + selection.StartPosition;
                logicalSelectionAnchor = editorWindowStart + selection.EndPosition;
                if (editorPaginationEnabled && editorPageIndexReady)
                {
                    int caretPage = FindEditorPageIndex(logicalCaretPosition);
                    if (caretPage != currentEditorPageIndex)
                    {
                        currentEditorPageIndex = caretPage;
                        UpdatePageDots();
                        // When the caret is exactly at a page boundary, move the
                        // active RichEditBox window to that page rather than leaving
                        // the cursor at the end of the previous screen.
                        if (selection.StartPosition == selection.EndPosition &&
                            editorPageStarts != null && caretPage >= 0 && caretPage < editorPageStarts.Count &&
                            editorWindowStart != editorPageStarts[caretPage])
                        {
                            LoadEditorWindowAtStart(editorPageStarts[caretPage], logicalCaretPosition,
                                logicalCaretPosition, 0, true);
                            return;
                        }
                    }
                }
            }
            if (typewriterModeEnabled) ScheduleTypewriterScroll();
            MaybeRebaseForCaret();
            // Focus follows the caret immediately. The focus routine only recolors
            // the sentence range (and, when it grows, just the new tail), not each
            // character as a separate visual operation.
            if (sentenceFocusEnabled)
            {
                sentenceFocusTimer.Stop();
                UpdateSentenceFocus();
            }
        }

        private void EditorTextBox_TextChanged(object sender, RoutedEventArgs e)
        {
            if (isApplyingMarkdown || isRestoringDocument || isApplyingSmartPunctuation || isLoadingEditorWindow) return;

            isSyncingEditorChange = true;
            bool synced = false;
            bool virtualReplacement = false;
            int caretNow = EditorTextBox.Document.Selection.StartPosition;
            try
            {
                if (hasVirtualSelection)
                {
                    virtualReplacement = SyncVirtualSelectionReplacement();
                    synced = virtualReplacement;
                    caretNow = EditorTextBox.Document.Selection.StartPosition;
                }
                else
                {
                    synced = SyncEditorChangeFromPendingInput(caretNow);
                    if (!synced) synced = SyncWholeEditorWindowFallback();
                }
                if (!synced) return;

                if (!virtualReplacement && !editorCaretDetached)
                {
                    logicalCaretPosition = editorWindowStart + caretNow;
                    logicalSelectionAnchor = editorWindowStart + EditorTextBox.Document.Selection.EndPosition;
                }
                lastCaretPos = caretNow;
                if (editorPaginationEnabled && editorPageIndexReady)
                {
                    int caretPage = FindEditorPageIndex(logicalCaretPosition);
                    if (caretPage != currentEditorPageIndex)
                    {
                        currentEditorPageIndex = caretPage;
                        UpdatePageDots();
                        if (caretPage >= 0 && caretPage < editorPageStarts.Count &&
                            editorWindowStart != editorPageStarts[caretPage])
                        {
                            LoadEditorWindowAtStart(editorPageStarts[caretPage], logicalCaretPosition,
                                logicalCaretPosition, 0, true);
                            caretNow = EditorTextBox.Document.Selection.StartPosition;
                            lastCaretPos = caretNow;
                        }
                    }
                }
            }
            finally
            {
                isSyncingEditorChange = false;
                hasPendingEdit = false;
                if (!synced) pendingEditKey = VirtualKey.None;
            }

            lastEditTicks = DateTime.UtcNow.Ticks;
            if (incrementalMarkdownTimer != null && incrementalMarkdownTimer.IsEnabled) incrementalMarkdownNeedsRestart = true;
            StopIncrementalMarkdownFormatting();
            // ScheduleAutoSave owns the stale-count retry. A cached count was
            // already adjusted synchronously in RecordEditorEdit; do not restart
            // a second timer on every keystroke.
            markdownTimer.Stop(); markdownTimer.Start();
            ScheduleAutoSave();
            ScheduleOutlineUpdate();

            // Russian keyboard layouts commonly produce a double quote with
            // Shift+2 (VirtualKey.Number2), not OEM_7 (0xDE). Include that key
            // as a candidate; ApplySmartPunctuation verifies the actual text
            // before replacing anything, so an ordinary digit 2 is untouched.
            if ((int)pendingEditKey == 0xDE ||
                (int)pendingEditKey == 0xBD ||
                pendingEditKey == VirtualKey.Number2)
                ApplySmartPunctuation();
            pendingEditKey = VirtualKey.None;
            if (typewriterModeEnabled) ScheduleTypewriterScroll();
            else ScheduleSlowScroll();
            if (virtualReplacement)
            {
                // SyncVirtualSelectionReplacement загружает окно уже у нового
                // абсолютного положения каретки.
            }
            else if (!editorPaginationEnabled && editorWindowLength != documentModel.Length)
            {
                // Continuous mode must keep one complete RichEditBox document.
                int absoluteCaret = Math.Max(0, Math.Min(documentModel.Length, editorWindowStart + caretNow));
                logicalCaretPosition = absoluteCaret;
                logicalSelectionAnchor = absoluteCaret;
                LoadEditorWindowAtStart(0, absoluteCaret, absoluteCaret, 0, true);
            }

            // Text/model are now synchronized and editVersion has been advanced.
            // Apply the full current sentence immediately instead of waiting for a
            // per-keystroke timer to expire.
            if (sentenceFocusEnabled)
            {
                sentenceFocusTimer.Stop();
                UpdateSentenceFocus();
            }
        }

        private void SelectWholeDocument()
        {
            virtualSelectionStart = 0;
            virtualSelectionEnd = documentModel.Length;
            hasVirtualSelection = true;
            ITextRange selection = EditorTextBox.Document.Selection;
            selection.SetRange(0, editorWindowLength);
            logicalCaretPosition = virtualSelectionEnd;
            logicalSelectionAnchor = virtualSelectionStart;
        }

        private void CopyVirtualSelection()
        {
            if (!hasVirtualSelection) return;
            int start = virtualSelectionStart;
            if (start < 0) start = 0;
            if (start > documentModel.Length) start = documentModel.Length;
            int end = virtualSelectionEnd;
            if (end < start) end = start;
            if (end > documentModel.Length) end = documentModel.Length;
            string text = documentModel.GetText(start, end - start);
            try
            {
                DataPackage package = new DataPackage();
                package.RequestedOperation = DataPackageOperation.Copy;
                package.SetText(text);
                Clipboard.SetContent(package);
                Clipboard.Flush();
            }
            catch { }
        }

        private void ReplaceVirtualSelection(string insertText)
        {
            if (!hasVirtualSelection) return;
            int start = virtualSelectionStart;
            if (start < 0) start = 0;
            if (start > documentModel.Length) start = documentModel.Length;
            int end = virtualSelectionEnd;
            if (end < start) end = start;
            if (end > documentModel.Length) end = documentModel.Length;
            insertText = NormalizeEditorLineEndings(insertText ?? String.Empty);
            string removed = documentModel.GetText(start, end - start);
            documentModel.Replace(start, end - start, insertText);
            RecordEditorEdit(start, removed, insertText);
            hasVirtualSelection = false;
            logicalCaretPosition = start + (insertText == null ? 0 : insertText.Length);
            logicalSelectionAnchor = logicalCaretPosition;
            editorCaretDetached = false;
            ScheduleAutoSave();
            LoadEditorWindowAround(logicalCaretPosition, logicalCaretPosition, 0);
            UpdateWordCount();
            ScheduleOutlineUpdate();
        }

        private async void PasteVirtualSelectionAsync()
        {
            if (!hasVirtualSelection) return;
            try
            {
                DataPackageView view = Clipboard.GetContent();
                if (view == null || !view.Contains(StandardDataFormats.Text)) return;
                string text = await view.GetTextAsync();
                ReplaceVirtualSelection(text);
            }
            catch { }
        }

        private bool SyncVirtualSelectionReplacement()
        {
            if (!hasVirtualSelection) return false;
            string inserted;
            try { EditorTextBox.Document.GetText(TextGetOptions.None, out inserted); }
            catch { return false; }
            if (inserted == null) inserted = String.Empty;
            int start = virtualSelectionStart;
            if (start < 0) start = 0;
            if (start > documentModel.Length) start = documentModel.Length;
            int end = virtualSelectionEnd;
            if (end < start) end = start;
            if (end > documentModel.Length) end = documentModel.Length;
            string removed = documentModel.GetText(start, end - start);
            documentModel.Replace(start, end - start, inserted);
            RecordEditorEdit(start, removed, inserted);
            hasVirtualSelection = false;
            logicalCaretPosition = start + inserted.Length;
            logicalSelectionAnchor = logicalCaretPosition;
            editorCaretDetached = false;
            LoadEditorWindowAround(logicalCaretPosition, logicalCaretPosition, 0);
            return true;
        }

        private void EditorTextBox_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (hasVirtualSelection && !hasPendingEdit)
                hasVirtualSelection = false;
        }

        private bool ReplaceLastInsertedEdit(int start, string oldInsertedText, string newInsertedText)
        {
            if (undoHistory.Count == 0) return false;
            EditorEditOperation operation = undoHistory[undoHistory.Count - 1];
            if (operation.RemovedText.Length != 0 || operation.Start != start ||
                !String.Equals(operation.InsertedText, oldInsertedText, StringComparison.Ordinal)) return false;
            operation.InsertedText = newInsertedText;
            operation.TimestampTicks = DateTime.UtcNow.Ticks;
            return true;
        }

        private void ApplySmartPunctuation()
        {
            ITextRange selection = EditorTextBox.Document.Selection;
            if (selection.StartPosition != selection.EndPosition) return;
            int caret = selection.StartPosition; if (caret <= 0) return;
            string previous; EditorTextBox.Document.GetRange(Math.Max(0, caret - 2), caret).GetText(TextGetOptions.None, out previous);
            string replacement = null; int replaceLength = 0;
            if (previous.Length >= 2 && previous.Substring(previous.Length - 2) == "--") { replacement = "—"; replaceLength = 2; }
            else if (previous.Length >= 1 && previous[previous.Length - 1] == '"')
            {
                char beforeQuote = previous.Length >= 2 ? previous[previous.Length - 2] : '\0';
                bool opening = caret <= 1 || Char.IsWhiteSpace(beforeQuote) || "([{—–-".IndexOf(beforeQuote) >= 0;
                replacement = opening ? "«" : "»"; replaceLength = 1;
            }
            if (replacement == null) return;
            int absoluteStart = editorWindowStart + caret - replaceLength;
            string removedText = documentModel.GetText(absoluteStart, replaceLength);
            isApplyingSmartPunctuation = true;
            try
            {
                ITextRange range = EditorTextBox.Document.GetRange(caret - replaceLength, caret);
                range.SetText(TextSetOptions.None, replacement);
                EditorTextBox.Document.Selection.SetRange(caret - replaceLength + replacement.Length, caret - replaceLength + replacement.Length);
                documentModel.Replace(absoluteStart, replaceLength, replacement);
                if (!ReplaceLastInsertedEdit(absoluteStart, removedText, replacement))
                    RecordEditorEdit(absoluteStart, removedText, replacement);
                else
                {
                    UpdateSentenceFocusProtectedSuffix(absoluteStart, removedText, replacement);
                    ApplyWordCountDeltaForEdit(absoluteStart, removedText, replacement, false);
                }
                editorWindowLength += replacement.Length - replaceLength;
                logicalCaretPosition = absoluteStart + replacement.Length;
                logicalSelectionAnchor = logicalCaretPosition;
                lastCaretPos = caret - replaceLength + replacement.Length;
            }
            finally { isApplyingSmartPunctuation = false; }
        }

        // GetRange(0,0) + Expand(Story) obtains the document extent without
        // allocating a second copy of the complete document.
        private ITextRange GetWholeDocumentRange()
        {
            ITextRange range = EditorTextBox.Document.GetRange(0, 0);
            range.Expand(TextRangeUnit.Story);
            return range;
        }

        private int GetDocumentEndPosition()
        {
            try
            {
                return GetWholeDocumentRange().EndPosition;
            }
            catch
            {
                return 0;
            }
        }

        private bool TryGetLocalParagraphText(int position, int maxLength,
            out int textStart, out string text, out int localPosition)
        {
            textStart = 0;
            text = String.Empty;
            localPosition = 0;
            try
            {
                int safePosition = Math.Max(0, Math.Min(editorWindowLength, position));
                int absolutePosition = editorWindowStart + safePosition;
                int paragraphStart = documentModel.FindLineStartAtOrBefore(absolutePosition);
                int paragraphEnd = documentModel.FindLineStartAtOrAfter(absolutePosition);
                if (paragraphEnd <= paragraphStart)
                    paragraphEnd = Math.Min(documentModel.Length, paragraphStart + maxLength);

                int activeStart = editorWindowStart;
                int activeEnd = editorWindowStart + editorWindowLength;
                int half = Math.Max(1, maxLength / 2);
                int start = Math.Max(activeStart, Math.Max(paragraphStart, absolutePosition - half));
                int end = Math.Min(activeEnd, Math.Min(paragraphEnd, start + maxLength));
                if (end - start < maxLength)
                    start = Math.Max(activeStart, Math.Max(paragraphStart, end - maxLength));
                if (end <= start) return false;

                text = documentModel.GetText(start, end - start);
                if (text == null) text = String.Empty;
                textStart = start - editorWindowStart;
                localPosition = Math.Max(0, Math.Min(text.Length, absolutePosition - start));
                return text.Length > 0;
            }
            catch
            {
                return false;
            }
        }

        // ========== Markdown ==========
        private void MarkdownTimer_Tick(object sender, object e) { markdownTimer.Stop(); ApplyMarkdownFormattingForCurrentBlock(); }

        private Color GetEditorBackgroundColor()
        {
            if (currentTheme == "Black") return Color.FromArgb(255, 0, 0, 0);
            if (currentTheme == "Light") return Color.FromArgb(255, 255, 255, 255);
            if (currentTheme == "Sepia") return Color.FromArgb(255, 242, 228, 185);
            if (currentTheme == "SolarizedLight") return Color.FromArgb(255, 253, 246, 227);
            if (currentTheme == "SolarizedBlack") return Color.FromArgb(255, 0, 43, 54);
            if (currentTheme == "SolarizedRed") return Color.FromArgb(255, 45, 10, 14);
            if (currentTheme == "SolarizedGray") return Color.FromArgb(255, 38, 42, 46);
            return Color.FromArgb(255, 29, 29, 29);
        }

        private Color GetEditorForegroundColor()
        {
            if (currentTheme == "Black" || currentTheme == "Standard") return Color.FromArgb(255, 236, 236, 236);
            if (currentTheme == "Light") return Color.FromArgb(255, 20, 20, 20);
            if (currentTheme == "SolarizedLight") return Color.FromArgb(255, 101, 123, 131);
            if (currentTheme == "SolarizedBlack") return Color.FromArgb(255, 131, 148, 150);
            if (currentTheme == "SolarizedRed") return Color.FromArgb(255, 245, 220, 220);
            if (currentTheme == "SolarizedGray") return Color.FromArgb(255, 220, 224, 228);
            return Color.FromArgb(255, 35, 29, 18);
        }

        private Color GetMarkdownAccentColor()
        {
            if (!IsLightEditorTheme(currentTheme)) return currentAccentColor;
            return Color.FromArgb(255,
                (byte)(currentAccentColor.R * 0.72),
                (byte)(currentAccentColor.G * 0.72),
                (byte)(currentAccentColor.B * 0.72));
        }
        private Color GetMarkdownBaseTextColor() { if (sentenceFocusEnabled) return GetNormalTextColor(); return GetEditorForegroundColor(); }

        // Formats one bounded paragraph/range. documentOffset maps local text indices
        // to RichEditBox positions. A single scanner avoids match-object allocations
        // and repeated full-block scans on ARM devices.
        private void ApplyMarkdownToTextRange(int documentOffset, string blockText, int caretPosition)
        {
            if (String.IsNullOrEmpty(blockText)) return;
            int endPosition = documentOffset + blockText.Length;
            float normalFontSize = (float)(EditorTextBox.FontSize * 0.75);
            ITextRange block = EditorTextBox.Document.GetRange(documentOffset, endPosition);
            var baseFormat = block.CharacterFormat;
            baseFormat.Size = normalFontSize;
            baseFormat.ForegroundColor = GetMarkdownBaseTextColor();
            baseFormat.Bold = FormatEffect.Off;
            baseFormat.Italic = FormatEffect.Off;
            baseFormat.Strikethrough = FormatEffect.Off;
            baseFormat.Underline = UnderlineType.None;

            if (markdownFormattingEnabled)
                ApplyMarkdownSyntax(blockText, documentOffset, true, caretPosition);

            // Apply focus after Markdown so the whole active sentence has one
            // consistent foreground and does not flicker during typing.
            ReapplySentenceFocusInRange(documentOffset, endPosition);
        }

        private void ApplyMarkdownSyntax(string text, int documentOffset, bool applyEffects, int caretPosition)
        {
            if (String.IsNullOrEmpty(text) || EditorTextBox == null) return;
            Color accent = GetMarkdownAccentColor();
            float normalFontSize = (float)(EditorTextBox.FontSize * 0.75);
            int lineStart = 0;

            // Each source line is parsed once. Open markers are tracked by integer
            // offsets; malformed Markdown cannot cause repeated suffix searches on
            // a long line (an O(n^2) case on low-power ARM devices).
            while (lineStart < text.Length)
            {
                int lineEnd = lineStart;
                while (lineEnd < text.Length && text[lineEnd] != '\r' && text[lineEnd] != '\n') lineEnd++;

                // ATX heading: one to six # characters at the beginning of a line.
                int hashes = 0;
                while (hashes < 6 && lineStart + hashes < lineEnd && text[lineStart + hashes] == '#') hashes++;
                if (hashes > 0 && lineStart + hashes < lineEnd &&
                    (text[lineStart + hashes] == ' ' || text[lineStart + hashes] == '\t'))
                {
                    int contentStart = lineStart + hashes;
                    while (contentStart < lineEnd && (text[contentStart] == ' ' || text[contentStart] == '\t')) contentStart++;
                    if (contentStart < lineEnd)
                    {
                        ITextRange heading = EditorTextBox.Document.GetRange(documentOffset + contentStart, documentOffset + lineEnd);
                        var headingFormat = heading.CharacterFormat;
                        headingFormat.ForegroundColor = accent;
                        if (applyEffects) headingFormat.Bold = FormatEffect.On;
                    }
                }

                int openBold = -1;
                int openItalic = -1;
                int openStrike = -1;
                int openWiki = -1;
                int openLink = -1;
                bool invalidWiki = false;
                bool invalidLink = false;
                int i = lineStart;

                while (i < lineEnd)
                {
                    char c = text[i];
                    char next = i + 1 < lineEnd ? text[i + 1] : '\0';
                    char previous = i > lineStart ? text[i - 1] : '\0';

                    // Wiki links [[name]]. Nested square brackets invalidate them.
                    if (c == '[' && next == '[')
                    {
                        if (openWiki < 0 && openLink < 0)
                        {
                            openWiki = i;
                            invalidWiki = false;
                        }
                        else if (openWiki >= 0) invalidWiki = true;
                        else invalidLink = true;
                        i += 2;
                        continue;
                    }
                    if (c == ']' && next == ']' && openWiki >= 0)
                    {
                        if (!invalidWiki && i > openWiki + 2)
                            ApplyMarkdownToken(openWiki, i, 2, 4, documentOffset, applyEffects, caretPosition, accent, normalFontSize);
                        openWiki = -1;
                        invalidWiki = false;
                        i += 2;
                        continue;
                    }
                    if (openWiki >= 0 && (c == '[' || c == ']')) invalidWiki = true;

                    // Ordinary [link], excluding wiki-link markers and nested brackets.
                    if (c == '[' && openWiki < 0 && previous != '[')
                    {
                        if (openLink < 0)
                        {
                            openLink = i;
                            invalidLink = false;
                        }
                        else invalidLink = true;
                    }
                    else if (c == ']' && openWiki < 0 && openLink >= 0)
                    {
                        if (next == ']') invalidLink = true;
                        else
                        {
                            if (!invalidLink && i > openLink + 1)
                                ApplyMarkdownToken(openLink, i, 1, 5, documentOffset, applyEffects, caretPosition, accent, normalFontSize);
                            openLink = -1;
                            invalidLink = false;
                        }
                    }

                    // Bold, strike and italic use independent pending offsets. Mixed
                    // inline styles can nest while keeping the parser allocation-light.
                    if (c == '*' && next == '*')
                    {
                        if (openBold < 0) openBold = i;
                        else
                        {
                            if (i > openBold + 2)
                                ApplyMarkdownToken(openBold, i, 2, 1, documentOffset, applyEffects, caretPosition, accent, normalFontSize);
                            openBold = -1;
                        }
                        i += 2;
                        continue;
                    }
                    if (c == '~' && next == '~')
                    {
                        if (openStrike < 0) openStrike = i;
                        else
                        {
                            if (i > openStrike + 2)
                                ApplyMarkdownToken(openStrike, i, 2, 3, documentOffset, applyEffects, caretPosition, accent, normalFontSize);
                            openStrike = -1;
                        }
                        i += 2;
                        continue;
                    }
                    if (c == '*' && previous != '*' && next != '*')
                    {
                        if (openItalic < 0) openItalic = i;
                        else
                        {
                            if (i > openItalic + 1)
                                ApplyMarkdownToken(openItalic, i, 1, 2, documentOffset, applyEffects, caretPosition, accent, normalFontSize);
                            openItalic = -1;
                        }
                    }
                    i++;
                }

                if (lineEnd >= text.Length) break;
                if (text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n')
                    lineStart = lineEnd + 2;
                else
                    lineStart = lineEnd + 1;
            }
        }

        private void ApplyMarkdownToken(int tokenStart, int closeStart, int markerLength, int kind,
            int documentOffset, bool applyEffects, int caretPosition, Color accent, float normalFontSize)
        {
            int contentStart = tokenStart + markerLength;
            int contentEnd = closeStart;
            int tokenEnd = closeStart + markerLength;
            if (contentEnd <= contentStart) return;

            ITextRange content = EditorTextBox.Document.GetRange(
                documentOffset + contentStart, documentOffset + contentEnd);
            var contentFormat = content.CharacterFormat;
            contentFormat.ForegroundColor = accent;
            if (applyEffects)
            {
                if (kind == 1) contentFormat.Bold = FormatEffect.On;
                else if (kind == 2) contentFormat.Italic = FormatEffect.On;
                else if (kind == 3) contentFormat.Strikethrough = FormatEffect.On;
                else if (kind == 4 || kind == 5) contentFormat.Underline = UnderlineType.Single;

                ApplyMarkdownMarker(documentOffset + tokenStart, documentOffset + contentStart, false, normalFontSize);
                ApplyMarkdownMarker(documentOffset + closeStart, documentOffset + tokenEnd, false, normalFontSize);
                if (caretPosition >= documentOffset + tokenStart && caretPosition <= documentOffset + tokenEnd)
                {
                    ApplyMarkdownMarker(documentOffset + tokenStart, documentOffset + contentStart, true, normalFontSize);
                    ApplyMarkdownMarker(documentOffset + closeStart, documentOffset + tokenEnd, true, normalFontSize);
                }
            }
        }

        private void ApplyMarkdownMarker(int start, int end, bool visible, float normalFontSize)
        {
            if (end <= start) return;
            ITextRange marker = EditorTextBox.Document.GetRange(start, end);
            var markerFormat = marker.CharacterFormat;
            if (visible)
            {
                markerFormat.Size = normalFontSize;
                markerFormat.ForegroundColor = GetMarkdownBaseTextColor();
            }
            else
            {
                if (end - start >= 2) markerFormat.Size = 1.0f;
                markerFormat.ForegroundColor = GetEditorBackgroundColor();
            }
        }

        private static List<string> SplitMarkdownLines(string value)
        {
            List<string> lines = new List<string>();
            if (value == null) return lines;
            int start = 0;
            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] != '\r' && value[i] != '\n') continue;
                lines.Add(value.Substring(start, i - start));
                if (value[i] == '\r' && i + 1 < value.Length && value[i + 1] == '\n') i++;
                start = i + 1;
            }
            lines.Add(value.Substring(start));
            return lines;
        }

        private static int GetMarkdownHeadingPrefixLength(string line)
        {
            if (String.IsNullOrEmpty(line)) return 0;
            int hashes = 0;
            while (hashes < 6 && hashes < line.Length && line[hashes] == '#') hashes++;
            if (hashes == 0 || hashes >= line.Length || (line[hashes] != ' ' && line[hashes] != '\t')) return 0;
            while (hashes < line.Length && (line[hashes] == ' ' || line[hashes] == '\t')) hashes++;
            return hashes;
        }

        // Sentence Focus must never repaint Markdown link syntax or link labels.
        // Links stay in their Markdown accent/marker formatting even when the
        // caret is inside the sentence that contains them.
        private int FindMarkdownLinkEndForFocus(string text, int start)
        {
            if (String.IsNullOrEmpty(text) || start < 0 || start >= text.Length || text[start] != '[')
                return -1;

            if (start + 1 < text.Length && text[start + 1] == '[')
            {
                for (int p = start + 2; p + 1 < text.Length; p++)
                {
                    if (text[p] == '\r' || text[p] == '\n') return -1;
                    if (text[p] == ']' && text[p + 1] == ']') return p + 2;
                }
                return -1;
            }

            int closeBracket = -1;
            for (int p = start + 1; p < text.Length; p++)
            {
                if (text[p] == '\r' || text[p] == '\n') return -1;
                if (text[p] == '\\' && p + 1 < text.Length) { p++; continue; }
                if (text[p] == '[') return -1;
                if (text[p] == ']') { closeBracket = p; break; }
            }
            if (closeBracket < 0) return -1;

            // Reference links: [label][reference]. Both bracket groups are Markdown
            // syntax and neither should receive the Sentence Focus overlay.
            if (closeBracket + 1 < text.Length && text[closeBracket + 1] == '[')
            {
                for (int p = closeBracket + 2; p < text.Length; p++)
                {
                    if (text[p] == '\r' || text[p] == '\n') return closeBracket + 1;
                    if (text[p] == ']' ) return p + 1;
                }
            }

            // Inline links: [label](destination), including nested URL parentheses.
            if (closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
            {
                int depth = 0;
                for (int p = closeBracket + 1; p < text.Length; p++)
                {
                    if (text[p] == '\r' || text[p] == '\n') return closeBracket + 1;
                    if (text[p] == '\\' && p + 1 < text.Length) { p++; continue; }
                    if (text[p] == '(') depth++;
                    else if (text[p] == ')')
                    {
                        depth--;
                        if (depth == 0) return p + 1;
                    }
                }
                return closeBracket + 1;
            }

            // Yumant also styles a standalone [label] token as a Markdown link.
            return closeBracket + 1;
        }

        private void ApplySentenceFocusColorExcludingMarkdownLinks(int start, int end)
        {
            if (EditorTextBox == null || end <= start) return;
            string text;
            try
            {
                EditorTextBox.Document.GetRange(start, end).GetText(TextGetOptions.None, out text);
            }
            catch { return; }
            if (String.IsNullOrEmpty(text)) return;

            int plainStart = 0;
            int i = 0;
            Color focusColor = GetFocusTextColor();
            while (i < text.Length)
            {
                if (text[i] != '[') { i++; continue; }
                int linkEnd = FindMarkdownLinkEndForFocus(text, i);
                if (linkEnd <= i) { i++; continue; }

                if (i > plainStart)
                    EditorTextBox.Document.GetRange(start + plainStart, start + i).CharacterFormat.ForegroundColor = focusColor;
                // Do not apply sentence focus to the link token itself. Its normal
                // Markdown formatting (accent label and invisible delimiters) stays.
                plainStart = linkEnd;
                i = linkEnd;
            }

            if (plainStart < text.Length)
                EditorTextBox.Document.GetRange(start + plainStart, end).CharacterFormat.ForegroundColor = focusColor;
        }

        private void ReapplySentenceFocusInRange(int rangeStart, int rangeEnd)
        {
            if (!sentenceFocusEnabled || previousSentenceStart < 0 || previousSentenceLength <= 0) return;
            int focusStart = Math.Max(previousSentenceStart, rangeStart);
            int focusEnd = Math.Min(previousSentenceStart + previousSentenceLength, rangeEnd);
            if (focusEnd <= focusStart) return;
            try
            {
                ApplySentenceFocusColorExcludingMarkdownLinks(focusStart, focusEnd);
            }
            catch { }
        }

        private void ApplyMarkdownFormattingForCurrentBlock()
        {
            if (isApplyingMarkdown || EditorTextBox == null) return;
            int caret = EditorTextBox.Document.Selection.StartPosition;
            int blockStart;
            int caretInBlock;
            string blockText;
            if (!TryGetLocalParagraphText(caret, MaxBlockFormatWindow,
                out blockStart, out blockText, out caretInBlock)) return;

            // ApplyMarkdownToTextRange preserves the current focus overlay. Do not
            // clear the whole previous sentence here: that caused a visible flash
            // every time Markdown formatting ran after a typed character.
            isApplyingMarkdown = true;
            try
            {
                ApplyMarkdownToTextRange(blockStart, blockText, blockStart + caretInBlock);
            }
            catch { }
            finally
            {
                isApplyingMarkdown = false;
                ScheduleTypewriterScroll();
            }

            if (sentenceFocusEnabled) UpdateSentenceFocus();
            if (incrementalMarkdownNeedsRestart && !isRestoringDocument)
            {
                incrementalMarkdownNeedsRestart = false;
                StartIncrementalMarkdownFormatting();
            }
        }

        // Инкрементальное форматирование без полной копии документа:
        // каждый тик читает ограниченный диапазон и форматирует небольшую порцию.
        // Во время набора обработка приостанавливается и запускается заново после паузы.
        private void StartIncrementalMarkdownFormatting()
        {
            if (EditorTextBox == null) return;
            StopIncrementalMarkdownFormatting();
            incrementalMarkdownLength = GetDocumentEndPosition();
            incrementalMarkdownVersion = editVersion;
            incrementalMarkdownPos = 0;
            incrementalMarkdownInLongLine = false;
            incrementalMarkdownStartTicks = DateTime.UtcNow.Ticks;
            incrementalMarkdownNeedsRestart = false;
            if (incrementalMarkdownLength <= 0) return;

            if (incrementalMarkdownTimer == null)
            {
                incrementalMarkdownTimer = new DispatcherTimer();
                incrementalMarkdownTimer.Interval = TimeSpan.FromMilliseconds(IncrementalMarkdownInterval);
                incrementalMarkdownTimer.Tick += IncrementalMarkdownTimer_Tick;
            }
            incrementalMarkdownTimer.Start();
        }

        private void StopIncrementalMarkdownFormatting()
        {
            if (incrementalMarkdownTimer != null) incrementalMarkdownTimer.Stop();
            incrementalMarkdownLength = 0;
            incrementalMarkdownPos = 0;
            incrementalMarkdownInLongLine = false;
        }

        private void IncrementalMarkdownTimer_Tick(object sender, object e)
        {
            if (EditorTextBox == null || isRestoringDocument || isApplyingMarkdown)
            {
                StopIncrementalMarkdownFormatting();
                return;
            }
            if (incrementalMarkdownVersion != editVersion || lastEditTicks > incrementalMarkdownStartTicks)
            {
                incrementalMarkdownNeedsRestart = true;
                StopIncrementalMarkdownFormatting();
                return;
            }
            if (incrementalMarkdownPos >= incrementalMarkdownLength)
            {
                StopIncrementalMarkdownFormatting();
                if (sentenceFocusEnabled) UpdateSentenceFocus();
                return;
            }

            try
            {
                isApplyingMarkdown = true;
                int readStart = incrementalMarkdownInLongLine
                    ? Math.Max(0, incrementalMarkdownPos - MarkdownChunkOverlap)
                    : incrementalMarkdownPos;
                int readEnd = Math.Min(incrementalMarkdownLength, readStart + MarkdownChunkSize);
                ITextRange readRange = EditorTextBox.Document.GetRange(readStart, readEnd);
                string chunk;
                readRange.GetText(TextGetOptions.None, out chunk);
                if (String.IsNullOrEmpty(chunk))
                {
                    StopIncrementalMarkdownFormatting();
                    if (sentenceFocusEnabled) UpdateSentenceFocus();
                    return;
                }

                int consumed = 0;
                int processedLines = 0;
                int processedChars = 0;
                while (consumed < chunk.Length && processedLines < MarkdownMaxLinesPerTick &&
                    processedChars < MarkdownMaxCharsPerTick)
                {
                    int delimiter = -1;
                    for (int i = consumed; i < chunk.Length; i++)
                    {
                        if (chunk[i] == '\n' || chunk[i] == '\r') { delimiter = i; break; }
                    }

                    if (delimiter < 0)
                    {
                        bool atDocumentEnd = readEnd >= incrementalMarkdownLength;
                        int remaining = chunk.Length - consumed;
                        if (atDocumentEnd)
                        {
                            string finalLine = chunk.Substring(consumed, remaining);
                            if (finalLine.Length > 0)
                                ApplyMarkdownToTextRange(readStart + consumed, finalLine, -1);
                            consumed += remaining;
                        }
                        else if (processedLines == 0)
                        {
                            int processLength = Math.Max(1, remaining - MarkdownChunkOverlap);
                            if (processLength > MarkdownMaxCharsPerTick) processLength = MarkdownMaxCharsPerTick;
                            string longPart = chunk.Substring(consumed, processLength);
                            ApplyMarkdownToTextRange(readStart + consumed, longPart, -1);
                            consumed += processLength;
                            incrementalMarkdownInLongLine = true;
                        }
                        break;
                    }

                    string line = chunk.Substring(consumed, delimiter - consumed);
                    if (line.Length > 0)
                        ApplyMarkdownToTextRange(readStart + consumed, line, -1);
                    int delimiterLength = 1;
                    if (chunk[delimiter] == '\r' && delimiter + 1 < chunk.Length && chunk[delimiter + 1] == '\n')
                        delimiterLength = 2;
                    consumed = delimiter + delimiterLength;
                    incrementalMarkdownInLongLine = false;
                    processedLines++;
                    processedChars += consumed;
                }

                if (consumed <= 0) consumed = Math.Min(chunk.Length, MarkdownMaxCharsPerTick);
                incrementalMarkdownPos = Math.Min(incrementalMarkdownLength, readStart + consumed);
                if (incrementalMarkdownPos >= incrementalMarkdownLength)
                    StopIncrementalMarkdownFormatting();
            }
            catch
            {
                StopIncrementalMarkdownFormatting();
            }
            finally
            {
                isApplyingMarkdown = false;
            }
            if (incrementalMarkdownTimer == null || !incrementalMarkdownTimer.IsEnabled)
            {
                if (sentenceFocusEnabled) UpdateSentenceFocus();
            }
        }

        private void ApplyMarkdownFormatting()
        {
            if (isApplyingMarkdown || EditorTextBox == null) return;
            string text;
            EditorTextBox.Document.GetText(TextGetOptions.None, out text);
            if (String.IsNullOrEmpty(text))
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            ITextRange selection = EditorTextBox.Document.Selection;
            int selectionStart = Math.Max(0, Math.Min(selection.StartPosition, text.Length));
            int selectionEnd = Math.Max(0, Math.Min(selection.EndPosition, text.Length));
            isApplyingMarkdown = true;
            try
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                ApplyMarkdownToTextRange(0, text, selectionStart);
                if (sentenceFocusEnabled)
                    ApplySentenceFocusOverlay(text, selectionStart);
                else
                {
                    previousSentenceStart = -1;
                    previousSentenceLength = 0;
                    previousSentenceVersion = -1;
                }
            }
            catch { }
            finally
            {
                try { EditorTextBox.Document.Selection.SetRange(selectionStart, selectionEnd); }
                catch { }
                isApplyingMarkdown = false;
                if (!suppressCaretAutoScroll) ScheduleTypewriterScroll();
            }
        }

        private void ApplyBasicForegroundOnly()
        {
            try
            {
                ITextRange all = GetWholeDocumentRange();
                if (all.EndPosition <= all.StartPosition) return;
                all.CharacterFormat.Size = (float)(EditorTextBox.FontSize * 0.75);
                all.CharacterFormat.ForegroundColor = GetMarkdownBaseTextColor();
                all.CharacterFormat.Bold = FormatEffect.Off;
                all.CharacterFormat.Italic = FormatEffect.Off;
                all.CharacterFormat.Strikethrough = FormatEffect.Off;
                all.CharacterFormat.Underline = UnderlineType.None;
            }
            catch { }
        }

        // Marker visibility is handled during the same token scan in ApplyMarkdownSyntax.

        // Приводит серии пустых строк к одному пустому абзацному разделителю.
        // Одиночные переводы строк (внутри абзаца) и весь текст сохраняются.
        private static string NormalizeParagraphLineBreaks(string text)
        {
            if (String.IsNullOrEmpty(text)) return String.Empty;

            System.Text.StringBuilder result = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                if (text[i] != '\r' && text[i] != '\n')
                {
                    result.Append(text[i]);
                    i++;
                    continue;
                }

                int scan = i;
                int breakCount = 0;
                while (scan < text.Length)
                {
                    if (text[scan] == '\r' || text[scan] == '\n')
                    {
                        // CRLF считается одним переводом строки.
                        if (text[scan] == '\r' && scan + 1 < text.Length && text[scan + 1] == '\n')
                            scan += 2;
                        else
                            scan++;
                        breakCount++;
                        continue;
                    }

                    // Пробелы на пустых строках не должны мешать нормализации.
                    if (text[scan] == ' ' || text[scan] == '\t')
                    {
                        int whitespaceEnd = scan;
                        while (whitespaceEnd < text.Length &&
                               (text[whitespaceEnd] == ' ' || text[whitespaceEnd] == '\t'))
                            whitespaceEnd++;
                        if (whitespaceEnd < text.Length &&
                            (text[whitespaceEnd] == '\r' || text[whitespaceEnd] == '\n'))
                        {
                            scan = whitespaceEnd;
                            continue;
                        }
                    }
                    break;
                }

                if (breakCount >= 2)
                {
                    // Ровно одна пустая строка между абзацами.
                    result.Append("\r\r");
                    i = scan;
                }
                else
                {
                    result.Append('\r');
                    // При одиночном переводе строки сохраняем пробелы после него.
                    i = scan;
                }
            }

            return result.ToString();
        }

        private void NormalizeParagraphSpacingButton_Click(object sender, RoutedEventArgs e)
        {
            if (documentModel == null || documentModel.Length == 0 || isProjectReadingMode)
                return;

            string original = documentModel.CreateSnapshot().ToText();
            string normalized = NormalizeParagraphLineBreaks(original);
            if (String.Equals(original, normalized, StringComparison.Ordinal))
            {
                if (StatusText != null) StatusText.Text = YumantLocalization.T("Лишних пустых строк нет");
                return;
            }

            // Используем штатный путь виртуального редактирования: операция
            // попадает в Undo, автосохранение, статистику и индекс страниц.
            SelectWholeDocument();
            ReplaceVirtualSelection(normalized);
            if (StatusText != null) StatusText.Text = YumantLocalization.T("Пустые строки нормализованы");
        }

        // Share uses the Windows 8.1 system share contract. The text is read
        // from an immutable snapshot so the share operation cannot interfere
        // with typing, Focus, Typewriter or the active RichEditBox window.
        private void ShareDocumentButton_Click(object sender, RoutedEventArgs e)
        {
            DataTransferManager.ShowShareUI();
        }

        private void MainPage_DataRequested(DataTransferManager sender, DataRequestedEventArgs e)
        {
            if (e == null || e.Request == null || e.Request.Data == null) return;

            string title = currentFile == null
                ? "Заметка из Yumant"
                : System.IO.Path.GetFileNameWithoutExtension(currentFile.Name);

            string text = String.Empty;
            try
            {
                if (documentModel != null)
                    text = documentModel.CreateSnapshot().ToText();
            }
            catch { text = String.Empty; }

            e.Request.Data.Properties.Title = String.IsNullOrWhiteSpace(title)
                ? "Заметка из Yumant" : title;
            e.Request.Data.Properties.Description = "Текстовый документ из Yumant";
            e.Request.Data.SetText(text ?? String.Empty);
        }

        // ========== Sentence Focus ==========
        private void SentenceFocusButton_Click(object sender, RoutedEventArgs e)
        {
            sentenceFocusEnabled = !sentenceFocusEnabled;
            previousSentenceStart = -1;
            previousSentenceLength = 0;
            focusProtectedSuffixStart = -1;
            if (sentenceFocusEnabled)
            {
                sentenceFocusTimer.Start();
                StatusText.Text = YumantLocalization.T("Sentence Focus включён");
                ReformatMarkdownDocument();
                UpdateSentenceFocus();
            }
            else
            {
                sentenceFocusTimer.Stop();
                RestoreEditorFormatting();
                StatusText.Text = YumantLocalization.T("Sentence Focus выключен");
            }
            SaveAllSettings();
        }

        private void SentenceFocusTimer_Tick(object sender, object e)
        {
            sentenceFocusTimer.Stop();
            if (!sentenceFocusEnabled || isUpdatingFocus || isApplyingMarkdown) return;
            UpdateSentenceFocus();
        }

        private Color GetNormalTextColor()
        {
            if (currentTheme == "Black") return Color.FromArgb(255, 104, 109, 117);
            if (currentTheme == "Light") return Color.FromArgb(255, 185, 185, 185);
            if (currentTheme == "Sepia") return Color.FromArgb(255, 155, 135, 95);
            return Color.FromArgb(255, 104, 109, 117);
        }

        private Color GetFocusTextColor() { return GetEditorForegroundColor(); }

        private void ApplyNormalColorToWholeDocument()
        {
            try
            {
                ITextRange range = GetWholeDocumentRange();
                if (range.EndPosition > range.StartPosition)
                    range.CharacterFormat.ForegroundColor = GetNormalTextColor();
            }
            catch { }
        }

        private static bool IsSentenceTerminator(char value)
        {
            return value == '.' || value == '!' || value == '?' || value == '…' ||
                   value == '。' || value == '！' || value == '？';
        }

        private static bool IsSentenceClosingCharacter(char value)
        {
            return value == '»' || value == '”' || value == '"' || value == '\'' ||
                   value == ')' || value == ']' || value == '}';
        }

        // A single newline is treated as a wrapped paragraph line; an empty line
        // separates paragraphs. This lets Focus cover a complete sentence that
        // continues on the next source line.
        private static bool IsParagraphBreakAt(string text, int index)
        {
            int p = index;
            while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
            if (p >= text.Length || (text[p] != '\r' && text[p] != '\n')) return false;
            if (text[p] == '\r' && p + 1 < text.Length && text[p + 1] == '\n') p += 2;
            else p++;
            while (p < text.Length && (text[p] == ' ' || text[p] == '\t')) p++;
            return p < text.Length && (text[p] == '\r' || text[p] == '\n');
        }

        private static bool IsParagraphBreakBefore(string text, int index)
        {
            int p = index - 1;
            while (p >= 0 && (text[p] == ' ' || text[p] == '\t')) p--;
            if (p < 0 || (text[p] != '\r' && text[p] != '\n')) return false;
            if (text[p] == '\n' && p > 0 && text[p - 1] == '\r') p--;
            p--;
            while (p >= 0 && (text[p] == ' ' || text[p] == '\t')) p--;
            return p >= 0 && (text[p] == '\r' || text[p] == '\n');
        }

        private bool TryGetCurrentSentence(string text, int selectionStart, int protectedSuffixStart, out int start, out int end)
        {
            start = 0;
            end = 0;
            if (String.IsNullOrEmpty(text)) return false;

            int caret = Math.Max(0, Math.Min(text.Length, selectionStart));
            int probe = caret;

            // When the caret is just after sentence punctuation (possibly followed
            // by spaces or closing quotes), keep focus on the sentence just ended.
            int punctuationPosition = probe - 1;
            while (punctuationPosition >= 0)
            {
                char trailing = text[punctuationPosition];
                if (trailing == '\r' || trailing == '\n')
                {
                    // Do not skip across a blank paragraph.
                    if (IsParagraphBreakBefore(text, punctuationPosition + 1)) break;
                    punctuationPosition--;
                }
                else if (Char.IsWhiteSpace(trailing) || IsSentenceClosingCharacter(trailing))
                    punctuationPosition--;
                else
                    break;
            }
            if (punctuationPosition >= 0 && IsSentenceTerminator(text[punctuationPosition]))
                probe = punctuationPosition;

            start = probe;
            while (start > 0)
            {
                if (IsSentenceTerminator(text[start - 1])) break;
                if (IsParagraphBreakBefore(text, start)) break;
                start--;
            }
            while (start < text.Length && Char.IsWhiteSpace(text[start]) &&
                   !IsParagraphBreakAt(text, start)) start++;

            end = probe;
            while (end < text.Length)
            {
                // This boundary is the start of text that existed before the user
                // began the unfinished sentence. Never include it in the active
                // highlight, even though there is not yet a period before it.
                if (protectedSuffixStart >= 0 && end >= protectedSuffixStart) break;

                if (IsSentenceTerminator(text[end]))
                {
                    end++;
                    while (end < text.Length && IsSentenceClosingCharacter(text[end])) end++;
                    break;
                }
                if (IsParagraphBreakAt(text, end)) break;

                // При наборе нового предложения между уже существующими caret
                // находится внутри незаконченного текста. Следующее исходное
                // предложение уже начинается с заглавной буквы, но у нового
                // предложения ещё нет завершающей точки. Не захватываем его
                // в подсветку вместе с редактируемым предложением.
                if (end >= caret && (text[end] == ' ' || text[end] == '\t'))
                {
                    int candidate = end;
                    while (candidate < text.Length &&
                           (text[candidate] == ' ' || text[candidate] == '\t'))
                        candidate++;
                    if (candidate > end && candidate < text.Length &&
                        Char.IsUpper(text[candidate]) &&
                        candidate > caret && end > 0 &&
                        text[end - 1] != ':' && text[end - 1] != ';' &&
                        text[end - 1] != ',' && text[end - 1] != '-' &&
                        text[end - 1] != '—')
                    {
                        break;
                    }
                }
                end++;
            }

            return end > start;
        }

        private void ApplySentenceFocusOverlay(string text, int caret)
        {
            if (!sentenceFocusEnabled || String.IsNullOrEmpty(text))
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            int start;
            int end;
            int protectedLocal = focusProtectedSuffixStart >= editorWindowStart &&
                                 focusProtectedSuffixStart <= editorWindowStart + text.Length
                ? focusProtectedSuffixStart - editorWindowStart : -1;
            if (protectedLocal < caret) protectedLocal = -1;
            if (!TryGetCurrentSentence(text, caret, protectedLocal, out start, out end))
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            // Full formatting has just reset the base color, so paint the complete
            // sentence in a single range operation.
            ApplySentenceFocusColorExcludingMarkdownLinks(start, end);
            previousSentenceStart = start;
            previousSentenceLength = end - start;
            previousSentenceVersion = editVersion;
        }

        private void RestoreFocusedRange(int start, int end)
        {
            if (end <= start || EditorTextBox == null) return;
            try
            {
                EditorTextBox.Document.GetRange(start, end).CharacterFormat.ForegroundColor = GetNormalTextColor();
                string oldText = documentModel != null
                    ? documentModel.GetText(editorWindowStart + start, end - start)
                    : String.Empty;
                RestoreMarkdownAccentInRange(oldText, start);
            }
            catch { }
        }

        private void ApplySentenceFocusDifference(int oldStart, int oldEnd, int newStart, int newEnd)
        {
            if (newEnd <= newStart) return;
            if (oldEnd <= oldStart)
            {
                ApplySentenceFocusColorExcludingMarkdownLinks(newStart, newEnd);
                return;
            }

            int overlapStart = Math.Max(oldStart, newStart);
            int overlapEnd = Math.Min(oldEnd, newEnd);
            if (overlapEnd <= overlapStart)
            {
                RestoreFocusedRange(oldStart, oldEnd);
                ApplySentenceFocusColorExcludingMarkdownLinks(newStart, newEnd);
                return;
            }

            // Keep the shared part highlighted. Only recolor the pieces that leave
            // or enter the active sentence. For normal typing this is usually just
            // one newly inserted character at the sentence end, so the sentence
            // never flashes off and on character by character.
            if (oldStart < overlapStart) RestoreFocusedRange(oldStart, overlapStart);
            if (overlapEnd < oldEnd) RestoreFocusedRange(overlapEnd, oldEnd);
            if (newStart < overlapStart)
                ApplySentenceFocusColorExcludingMarkdownLinks(newStart, overlapStart);
            if (overlapEnd < newEnd)
                ApplySentenceFocusColorExcludingMarkdownLinks(overlapEnd, newEnd);
        }

        private bool TryGetCurrentSentenceInEditorWindow(int caretInEditor, out int startInEditor, out int endInEditor)
        {
            startInEditor = 0;
            endInEditor = 0;
            if (documentModel == null || editorWindowLength <= 0) return false;

            int documentStart = Math.Max(0, editorWindowStart);
            int documentEnd = Math.Min(documentModel.Length, editorWindowStart + editorWindowLength);
            if (documentEnd <= documentStart) return false;

            int absoluteCaret = editorWindowStart + Math.Max(0, Math.Min(editorWindowLength, caretInEditor));
            if (absoluteCaret < documentStart) absoluteCaret = documentStart;
            if (absoluteCaret > documentEnd) absoluteCaret = documentEnd;
            if (focusProtectedSuffixStart >= 0 && absoluteCaret > focusProtectedSuffixStart)
                focusProtectedSuffixStart = -1;

            int initialContext = Math.Max(1024, SentenceFocusWindow / 2);
            int leftContext = initialContext;
            int rightContext = initialContext;
            int scanStart = Math.Max(documentStart, absoluteCaret - leftContext);
            int scanEnd = Math.Min(documentEnd, absoluteCaret + rightContext);
            int sentenceStart = 0;
            int sentenceEnd = 0;
            bool found = false;

            while (true)
            {
                string text = documentModel.GetText(scanStart, scanEnd - scanStart);
                int localCaret = absoluteCaret - scanStart;
                int protectedLocal = focusProtectedSuffixStart >= absoluteCaret &&
                                     focusProtectedSuffixStart >= scanStart &&
                                     focusProtectedSuffixStart <= scanEnd
                    ? focusProtectedSuffixStart - scanStart : -1;
                if (!TryGetCurrentSentence(text, localCaret, protectedLocal, out sentenceStart, out sentenceEnd))
                    return false;

                bool needMoreLeft = scanStart > documentStart && sentenceStart == 0;
                bool reachedProtectedBoundary = protectedLocal >= 0;
                bool needMoreRight = !reachedProtectedBoundary && scanEnd < documentEnd && sentenceEnd >= text.Length;
                if (!needMoreLeft && !needMoreRight)
                {
                    found = true;
                    break;
                }

                int currentLength = Math.Max(1, scanEnd - scanStart);
                if (needMoreLeft)
                {
                    leftContext = Math.Max(leftContext * 2, currentLength);
                    scanStart = Math.Max(documentStart, absoluteCaret - leftContext);
                }
                if (needMoreRight)
                {
                    rightContext = Math.Max(rightContext * 2, currentLength);
                    scanEnd = Math.Min(documentEnd, absoluteCaret + rightContext);
                }

                // If the sentence genuinely spans the remaining document/page,
                // the next pass reaches its real edge and terminates. Avoid an
                // arbitrary cap that would highlight only half of a long sentence.
                if (scanStart == documentStart && scanEnd == documentEnd)
                {
                    string completeText = documentModel.GetText(documentStart, documentEnd - documentStart);
                    int completeCaret = absoluteCaret - documentStart;
                    int completeProtectedBoundary = focusProtectedSuffixStart >= absoluteCaret &&
                                                    focusProtectedSuffixStart <= documentEnd
                        ? focusProtectedSuffixStart - documentStart : -1;
                    found = TryGetCurrentSentence(completeText, completeCaret, completeProtectedBoundary, out sentenceStart, out sentenceEnd);
                    if (!found) return false;
                    sentenceStart += documentStart;
                    sentenceEnd += documentStart;
                    startInEditor = sentenceStart - editorWindowStart;
                    endInEditor = sentenceEnd - editorWindowStart;
                    return endInEditor > startInEditor;
                }
            }

            if (!found) return false;
            startInEditor = scanStart + sentenceStart - editorWindowStart;
            endInEditor = scanStart + sentenceEnd - editorWindowStart;
            if (startInEditor < 0) startInEditor = 0;
            if (endInEditor > editorWindowLength) endInEditor = editorWindowLength;
            return endInEditor > startInEditor;
        }

        private void UpdateSentenceFocus()
        {
            if (!sentenceFocusEnabled || isUpdatingFocus || isApplyingMarkdown ||
                EditorTextBox == null || documentModel == null) return;

            ITextRange currentSelection = EditorTextBox.Document.Selection;
            int caret = currentSelection.StartPosition;
            if (caret < 0) caret = 0;
            if (caret > editorWindowLength) caret = editorWindowLength;
            if (focusProtectedSuffixStart >= 0 &&
                (currentSelection.StartPosition != currentSelection.EndPosition ||
                 editorWindowStart + caret > focusProtectedSuffixStart))
                focusProtectedSuffixStart = -1;

            // If the caret stays inside the already focused sentence and the edit
            // did not change sentence/paragraph boundaries, the entire sentence is
            // already highlighted. Do not scan or repaint it for every keypress.
            if (previousSentenceStart >= 0 && previousSentenceLength > 0 &&
                previousSentenceVersion == editVersion &&
                caret >= previousSentenceStart && caret <= previousSentenceStart + previousSentenceLength)
                return;

            // Do not materialize the entire document in continuous mode. Search
            // outward from the caret in expanding chunks until both sentence
            // boundaries are known (or the actual document/page edge is reached).
            // Normal typing therefore reads only a few KB even in very large files.
            int newStart;
            int newEnd;
            if (!TryGetCurrentSentenceInEditorWindow(caret, out newStart, out newEnd))
            {
                RestorePreviousSentenceFocus();
                return;
            }

            if (newStart == previousSentenceStart &&
                newEnd - newStart == previousSentenceLength &&
                previousSentenceVersion == editVersion)
                return;

            isUpdatingFocus = true;
            try
            {
                int oldStart = previousSentenceStart;
                int oldEnd = oldStart >= 0 ? oldStart + previousSentenceLength : oldStart;
                ApplySentenceFocusDifference(oldStart, oldEnd, newStart, newEnd);
                previousSentenceStart = newStart;
                previousSentenceLength = newEnd - newStart;
                previousSentenceVersion = editVersion;
            }
            catch { }
            finally { isUpdatingFocus = false; }
        }

        private void RestorePreviousSentenceFocus()
        {
            if (previousSentenceStart < 0 || previousSentenceLength <= 0 || EditorTextBox == null)
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                previousSentenceVersion = -1;
                return;
            }

            RestoreFocusedRange(previousSentenceStart, previousSentenceStart + previousSentenceLength);
            previousSentenceStart = -1;
            previousSentenceLength = 0;
            previousSentenceVersion = -1;
        }

        private void RestoreMarkdownAccentInRange(string rangeText, int documentOffset)
        {
            if (!markdownFormattingEnabled || String.IsNullOrEmpty(rangeText)) return;
            // The focused foreground has just been restored to the base color.
            // Re-run the lightweight scanner in accent-only mode; markers remain hidden.
            ApplyMarkdownSyntax(rangeText, documentOffset, false, -1);
        }

        private void RestoreEditorFormatting()
        {
            previousSentenceStart = -1;
            previousSentenceLength = 0;
            ReformatMarkdownDocument();
        }

        private void ReformatMarkdownDocument()
        {
            StopIncrementalMarkdownFormatting();
            int documentLength = GetDocumentEndPosition();
            if (documentLength <= 0)
            {
                previousSentenceStart = -1;
                previousSentenceLength = 0;
                return;
            }
            if (documentLength <= SmallDocumentThreshold)
            {
                ApplyMarkdownFormatting();
                return;
            }
            StartIncrementalMarkdownFormatting();
        }

        // ========== Счётчик слов ==========
        private async void UpdateWordCount()
        {
            int version = editVersion;
            if (cachedWordCountVersion == version)
            {
                UpdateWordCountDisplay(cachedWordCount);
                return;
            }

            // One background baseline scan per document/version. While it runs,
            // tracked edits are accumulated as tiny word-count deltas so the
            // completed result is immediately current rather than forcing a rescan.
            if (wordCountRefreshRunning || documentModel == null) return;
            wordCountRefreshRunning = true;
            try
            {
                VirtualTextDocument.VirtualTextDocumentSnapshot snapshot = documentModel.CreateSnapshot();
                wordCountBaselineVersion = version;
                wordCountBaselineDelta = 0;
                wordCountBaselineInvalid = false;
                wordCountDeltaRecordedVersion = -1;
                wordCountBaselinePending = true;
                int words = await Task.Run(() => snapshot.CountWords());

                if (wordCountBaselinePending && wordCountBaselineVersion == version && !wordCountBaselineInvalid)
                {
                    cachedWordCount = Math.Max(0, words + wordCountBaselineDelta);
                    cachedWordCountVersion = editVersion;
                    wordCountBaselinePending = false;
                    UpdateWordCountDisplay(cachedWordCount);
                    if (wordCountTimer != null) wordCountTimer.Stop();
                }
                else if (version == editVersion)
                {
                    cachedWordCount = words;
                    cachedWordCountVersion = version;
                    wordCountBaselinePending = false;
                    UpdateWordCountDisplay(words);
                    if (wordCountTimer != null) wordCountTimer.Stop();
                }
                else
                {
                    wordCountBaselinePending = false;
                    if (wordCountTimer != null)
                    {
                        wordCountTimer.Interval = TimeSpan.FromMilliseconds(250);
                        wordCountTimer.Stop();
                        wordCountTimer.Start();
                    }
                }
            }
            catch
            {
                wordCountBaselinePending = false;
                if (wordCountTimer != null)
                {
                    wordCountTimer.Interval = TimeSpan.FromMilliseconds(500);
                    wordCountTimer.Stop();
                    wordCountTimer.Start();
                }
            }
            finally
            {
                wordCountRefreshRunning = false;
            }
        }

        // A local splice can only affect the word boundary at its two edges.
        // This path is O(inserted + removed text) and runs synchronously on UI;
        // for normal typing this means reading one character on either side.
        private void ApplyWordCountDeltaForEdit(int start, string removedText, string insertedText, bool versionWillAdvance)
        {
            if (documentModel == null) return;
            removedText = removedText ?? String.Empty;
            insertedText = insertedText ?? String.Empty;
            if (String.Equals(removedText, insertedText, StringComparison.Ordinal)) return;

            int safeStart = Math.Max(0, Math.Min(documentModel.Length, start));
            string left = safeStart > 0 ? documentModel.GetText(safeStart - 1, 1) : String.Empty;
            int rightStart = safeStart + insertedText.Length;
            string right = rightStart < documentModel.Length
                ? documentModel.GetText(rightStart, 1)
                : String.Empty;
            int oldLocalWords = CountWordsFast(left + removedText + right);
            int newLocalWords = CountWordsFast(left + insertedText + right);
            int delta = newLocalWords - oldLocalWords;

            if (cachedWordCountVersion == editVersion)
            {
                cachedWordCount += delta;
                if (cachedWordCount < 0) cachedWordCount = 0;
                cachedWordCountVersion = versionWillAdvance ? editVersion + 1 : editVersion;
                UpdateWordCountDisplay(cachedWordCount);
            }

            if (wordCountBaselinePending && wordCountBaselineVersion <= editVersion)
            {
                wordCountBaselineDelta += delta;
                wordCountDeltaRecordedVersion = editVersion;
            }
        }

        private void UpdateWordCountDisplay(int words)
        {
            if (WordCountText != null)
                WordCountText.Visibility = (ShowWordCountToggle == null || ShowWordCountToggle.IsOn)
                    ? Visibility.Visible : Visibility.Collapsed;
            if (!ReferenceEquals(goalCachedFor, currentFile))
            {
                goalCachedFor = currentFile;
                currentFileGoal = FileGoalSettings.Get(currentFile);
            }
            if (currentFileGoal > 0)
            {
                if (WordCountText != null) WordCountText.Text = words.ToString() + " / " + currentFileGoal.ToString();
                if (FileGoalProgressBar != null)
                {
                    FileGoalProgressBar.Value = Math.Min(100.0, (double)words * 100.0 / currentFileGoal);
                    FileGoalProgressBar.Visibility = (ShowFileGoalProgressToggle == null || ShowFileGoalProgressToggle.IsOn)
                        ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            else
            {
                if (WordCountText != null) WordCountText.Text = words.ToString();
                if (FileGoalProgressBar != null) FileGoalProgressBar.Visibility = Visibility.Collapsed;
            }
        }

        private int CountWordsFast(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) return 0;
            int count = 0;
            bool inWord = false;
            for (int i = 0; i < text.Length; i++)
            {
                if (Char.IsWhiteSpace(text[i])) inWord = false;
                else if (!inWord) { inWord = true; count++; }
            }
            return count;
        }

        // ========== Шрифт / размер / ширина / тема ==========
        private void FontFamilyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FontFamilyComboBox.SelectedItem == null) return;
            ApplySelectedFont(FontFamilyComboBox.SelectedItem.ToString()); SaveAllSettings();
        }

        private void ApplySelectedFont(string fontName)
        {
            EditorTextBox.FontFamily = fontName == EmbeddedFontName ? new FontFamily(EmbeddedFontUri) : new FontFamily(fontName);
            SchedulePageLayoutRebuild();
        }

        // Смена размера шрифта — НЕ переформатирует markdown. Просто меняет
        // базовый размер RichEditBox. На Surface RT переформат на каждое
        // движение слайдера = фризы. Markdown доедет через markdownTimer (2500 мс).
        private void FontSizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (EditorTextBox == null || FontSizeValueText == null) return;
            EditorTextBox.FontSize = e.NewValue;
            FontSizeValueText.Text = ((int)e.NewValue).ToString();
            SaveAllSettings();
            SchedulePageLayoutRebuild();
        }

        private void EditorWidthSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (EditorContainer == null || EditorWidthValueText == null) return;
            EditorContainer.Width = e.NewValue; EditorWidthValueText.Text = ((int)e.NewValue).ToString() + " px";
            SaveAllSettings();
            SchedulePageLayoutRebuild();
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!settingsLoaded || ThemeComboBox == null || ThemeComboBox.SelectedItem == null) return;
            ComboBoxItem item = ThemeComboBox.SelectedItem as ComboBoxItem;
            if (item == null || item.Tag == null) return;
            string selectedTheme = item.Tag.ToString();
            if (selectedTheme != "Standard" && selectedTheme != "Black" && selectedTheme != "Light" && selectedTheme != "Sepia" &&
                selectedTheme != "SolarizedLight" && selectedTheme != "SolarizedBlack" && selectedTheme != "SolarizedRed" && selectedTheme != "SolarizedGray")
                return;
            currentTheme = selectedTheme;
            ApplyTheme(currentTheme);
            SaveAllSettings();
        }

        // ========== Акцентный цвет ==========
        private void AccentColorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!settingsLoaded || AccentColorComboBox == null || AccentColorComboBox.SelectedItem == null) return;
            ComboBoxItem item = AccentColorComboBox.SelectedItem as ComboBoxItem; if (item == null || item.Tag == null) return;
            currentAccentHex = NormalizeAccentHex(item.Tag.ToString()); currentAccentColor = ParseAccentColor(currentAccentHex);
            SaveAllSettings(); ApplySelectedAccentColor();
        }

        private async void CustomAccentButton_Click(object sender, RoutedEventArgs e)
        {
            string initialColor = String.Format("#{0:X2}{1:X2}{2:X2}", currentAccentColor.R, currentAccentColor.G, currentAccentColor.B);
            string enteredHex = await YumantDialogs.ShowTextInputAsync("Свой акцентный цвет", "Цвет в формате #RRGGBB", initialColor, "Применить", currentAccentColor);
            if (enteredHex == null) return;
            string normalized = NormalizeAccentHex(enteredHex);
            if (normalized == "#BE6923" && !String.Equals(enteredHex.Trim(), "#BE6923", StringComparison.OrdinalIgnoreCase))
            { MessageDialog invalid = new MessageDialog(YumantLocalization.T("Введи цвет в формате #RRGGBB.")); await invalid.ShowAsync(); return; }
            currentAccentHex = normalized; currentAccentColor = ParseAccentColor(normalized);
            SaveAllSettings(); ApplySelectedAccentColor(); SelectAccentComboItem(AccentColorComboBox, normalized);
        }

        private void ApplySelectedAccentColor()
        {
            if (CloseSettingsButton != null)
            {
                CloseSettingsButton.Background = new SolidColorBrush(GetThemeAwareAccentSurfaceColor());
                CloseSettingsButton.Foreground = new SolidColorBrush(GetEditorForegroundColor());
            }
            if (FileGoalProgressBar != null) FileGoalProgressBar.Foreground = new SolidColorBrush(GetMarkdownAccentColor());
            ApplySharedUiPalette(IsLightEditorTheme(currentTheme), GetEditorForegroundColor());
            previousSentenceStart = -1; previousSentenceLength = 0;
            if (markdownTimer != null) { markdownTimer.Stop(); markdownTimer.Start(); }
        }

        private void SelectAccentComboItem(ComboBox comboBox, string hex)
        {
            if (comboBox == null) return;
            foreach (object value in comboBox.Items)
            {
                ComboBoxItem item = value as ComboBoxItem;
                if (item != null && item.Tag != null && String.Equals(NormalizeAccentHex(item.Tag.ToString()), hex, StringComparison.OrdinalIgnoreCase))
                { comboBox.SelectedItem = item; return; }
            }
            for (int i = comboBox.Items.Count - 1; i >= 0; i--)
            {
                ComboBoxItem existingCustom = comboBox.Items[i] as ComboBoxItem;
                if (existingCustom != null && existingCustom.Tag != null && existingCustom.Content != null && existingCustom.Content.ToString().StartsWith("Пользовательский цвет", StringComparison.Ordinal))
                    comboBox.Items.RemoveAt(i);
            }
            ComboBoxItem customItem = new ComboBoxItem { Content = YumantLocalization.T("Пользовательский цвет (") + hex + ")", Tag = hex };
            comboBox.Items.Add(customItem); comboBox.SelectedItem = customItem;
        }

        private string NormalizeAccentHex(string value)
        {
            if (String.IsNullOrEmpty(value)) return "#BE6923";
            value = value.Trim();
            if (String.Equals(value, "SYSTEM", StringComparison.OrdinalIgnoreCase)) return "SYSTEM";
            if (!value.StartsWith("#")) value = "#" + value;
            if (value.Length != 7) return "#BE6923";
            try { Convert.ToByte(value.Substring(1, 2), 16); Convert.ToByte(value.Substring(3, 2), 16); Convert.ToByte(value.Substring(5, 2), 16); return value.ToUpperInvariant(); }
            catch { return "#BE6923"; }
        }

        private Color ParseAccentColor(string hex)
        {
            hex = NormalizeAccentHex(hex);
            if (hex == "SYSTEM") return App.GetSystemAccentColor();
            byte red = Convert.ToByte(hex.Substring(1, 2), 16); byte green = Convert.ToByte(hex.Substring(3, 2), 16); byte blue = Convert.ToByte(hex.Substring(5, 2), 16);
            return Color.FromArgb(255, red, green, blue);
        }

        // ========== Typewriter Mode ==========
        private void TypewriterModeToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!settingsLoaded || TypewriterModeToggle == null) return;

            bool wasReadingScroll = typewriterReadingScrollActive;
            typewriterModeEnabled = TypewriterModeToggle.IsOn;
            typewriterReadingScrollActive = false;

            if (EditorScrollViewer != null)
                EditorScrollViewer.IsTabStop = false;

            SaveAllSettings();
            UpdateSpacers();

            // When Typewriter is turned off, its half-viewport spacers disappear.
            // The ScrollViewer may clamp its offset while those spacers are removed,
            // leaving the insertion point outside the visible area. Restore the
            // ordinary editor viewport only after the new layout has completed.
            if (!typewriterModeEnabled)
                RestoreCaretVisibilityAfterTypewriterExit(wasReadingScroll);
        }

        private void RestoreCaretVisibilityAfterTypewriterExit(bool restoreEditorFocus)
        {
            if (EditorTextBox == null || EditorScrollViewer == null) return;

            if (scrollDebounceTimer != null)
                scrollDebounceTimer.Stop();

#pragma warning disable 4014 // UI layout and caret geometry must be read on the dispatcher.
            Window.Current.Dispatcher.RunAsync(CoreDispatcherPriority.Low, delegate
            {
                if (typewriterModeEnabled || EditorTextBox == null || EditorScrollViewer == null)
                    return;

                try
                {
                    EditorTextBox.UpdateLayout();
                    EditorScrollViewer.UpdateLayout();

                    // Reading-scroll mode deliberately moved keyboard focus to the
                    // outer ScrollViewer. Return it to the editor after spacers have
                    // collapsed, without changing the logical or native selection.
                    if (restoreEditorFocus)
                        EditorTextBox.Focus(FocusState.Programmatic);

                    typewriterProgrammaticOffset = Double.NaN;
                    UpdateScrollForCaret();
                }
                catch { }

                // UpdateSpacers schedules the normal debounce as well. The direct
                // visibility correction above is more accurate after a layout pass.
                if (scrollDebounceTimer != null)
                    scrollDebounceTimer.Stop();
            });
#pragma warning restore 4014
        }

        // В typewriter mode: debounce 120 мс — каретка должна быть по центру
        // почти сразу. В обычном режиме: debounce 500 мс — прокручиваем только
        // после явной паузы, чтобы не дёргать GetRect на каждый ввод.
        private void ScheduleTypewriterScroll()
        {
            if (typewriterModeEnabled && typewriterReadingScrollActive) return;
            EnsureScrollDebounceTimer();
            scrollDebounceTimer.Stop();
            scrollDebounceTimer.Interval = TimeSpan.FromMilliseconds(
                typewriterModeEnabled ? ScrollDebounceTypewriter : ScrollDebounceNormal);
            scrollDebounceTimer.Start();
        }

        // Отдельный, ещё более редкий вызов для обычного режима при наборе.
        private void ScheduleSlowScroll()
        {
            EnsureScrollDebounceTimer();
            scrollDebounceTimer.Stop();
            scrollDebounceTimer.Interval = TimeSpan.FromMilliseconds(ScrollDebounceNormal);
            scrollDebounceTimer.Start();
        }

        private void EnsureScrollDebounceTimer()
        {
            if (scrollDebounceTimer != null) return;
            scrollDebounceTimer = new DispatcherTimer();
            scrollDebounceTimer.Tick += delegate
            {
                scrollDebounceTimer.Stop();
                UpdateScrollForCaret();
            };
        }

        private void UpdateScrollForCaret()
        {
            if (EditorTextBox == null || EditorScrollViewer == null) return;
            if (typewriterModeEnabled && typewriterReadingScrollActive) return;
            if (isTypewriterScrolling) return;

            try
            {
                isTypewriterScrolling = true;

                if (typewriterModeEnabled) EditorTextBox.UpdateLayout();

                Rect caretRect;
                int hit;
                EditorTextBox.Document.Selection.GetRect(PointOptions.ClientCoordinates,
                                                         out caretRect, out hit);

                double viewportHeight = EditorScrollViewer.ViewportHeight;
                if (viewportHeight <= 0) return;

                double topSpacerHeight = TopSpacer != null ? TopSpacer.Height : 0;
                double caretAbsoluteY = topSpacerHeight + caretRect.Y;
                double currentOffset = EditorScrollViewer.VerticalOffset;
                double maxOffset = EditorScrollViewer.ScrollableHeight;

                double targetOffset;

                if (typewriterModeEnabled)
                {
                    targetOffset = caretAbsoluteY - viewportHeight / 2.0;
                }
                else
                {
                    const double margin = 40.0;
                    double caretViewportY = caretAbsoluteY - currentOffset;

                    if (caretViewportY < margin) targetOffset = caretAbsoluteY - margin;
                    else if (caretViewportY > viewportHeight - margin) targetOffset = caretAbsoluteY - viewportHeight + margin;
                    else return;
                }

                if (targetOffset < 0) targetOffset = 0;
                if (targetOffset > maxOffset) targetOffset = maxOffset;
                if (Math.Abs(targetOffset - currentOffset) < 0.5) return;

                typewriterProgrammaticOffset = targetOffset;
                EditorScrollViewer.ChangeView(null, targetOffset, null, true);
            }
            catch { }
            finally
            {
                isTypewriterScrolling = false;
            }
        }
    }
}