using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Yumant
{
    // Implicit-treap piece table. The RichEditBox contains only a small active
    // window; this model keeps the complete document without rebuilding its
    // string on every keystroke. Insert/delete/get-range are O(log pieces).
    internal sealed class VirtualTextDocument
    {
        private const int AddedChunkCapacity = 4096;

        internal struct Piece
        {
            public int SourceId; // -1 = original text, >= 0 = added chunk
            public int Start;
            public int Length;

            public Piece(int sourceId, int start, int length)
            {
                SourceId = sourceId;
                Start = start;
                Length = length;
            }
        }

        private sealed class AddedChunk
        {
            public string Text;
            public StringBuilder Builder;
            public int Length;

            public AddedChunk()
            {
                Builder = new StringBuilder(AddedChunkCapacity);
                Length = 0;
            }

            public char GetChar(int index)
            {
                return Text != null ? Text[index] : Builder[index];
            }

            public void Append(string value)
            {
                Builder.Append(value);
                Length += value.Length;
            }

            public string GetText(int start, int count)
            {
                return Text != null ? Text.Substring(start, count) : Builder.ToString(start, count);
            }

            public string MakeSnapshot()
            {
                return Text ?? Builder.ToString();
            }

            public void Seal()
            {
                if (Text == null)
                {
                    Text = Builder.ToString();
                    Builder = null;
                }
            }
        }

        private sealed class Node
        {
            public Piece Value;
            public uint Priority;
            public Node Left;
            public Node Right;
            public int TotalLength;

            public Node(Piece value, uint priority)
            {
                Value = value;
                Priority = priority;
                TotalLength = value.Length;
            }
        }

        private string originalText = String.Empty;
        private readonly List<AddedChunk> addedChunks = new List<AddedChunk>();
        private AddedChunk activeAddedChunk;
        private Node root;
        private int length;
        private uint prioritySeed = 0x9E3779B9;

        public int Length { get { return length; } }

        public void Reset(string text)
        {
            originalText = text ?? String.Empty;
            addedChunks.Clear();
            activeAddedChunk = null;
            root = null;
            length = originalText.Length;
            if (length > 0)
                root = new Node(new Piece(-1, 0, length), NextPriority());
        }

        public string GetText(int start, int count)
        {
            if (count <= 0 || length == 0) return String.Empty;
            if (start < 0) start = 0;
            if (start >= length) return String.Empty;
            if (count > length - start) count = length - start;

            StringBuilder result = new StringBuilder(count);
            AppendRange(root, 0, start, start + count, result);
            return result.ToString();
        }

        public void Replace(int start, int removeLength, string insertText)
        {
            if (start < 0) start = 0;
            if (start > length) start = length;
            if (removeLength < 0) removeLength = 0;
            if (removeLength > length - start) removeLength = length - start;

            if (removeLength > 0)
            {
                Node left;
                Node remainder;
                Node removed;
                Node right;
                Split(root, start, out left, out remainder);
                Split(remainder, removeLength, out removed, out right);
                root = MergeAdjacent(left, right);
                length -= removeLength;
            }

            if (!String.IsNullOrEmpty(insertText))
                Insert(start, insertText);
        }

        public string GetCharAt(int position)
        {
            if (position < 0 || position >= length) return String.Empty;
            Node node = root;
            int index = position;
            while (node != null)
            {
                int leftLength = GetLength(node.Left);
                if (index < leftLength)
                {
                    node = node.Left;
                }
                else if (index < leftLength + node.Value.Length)
                {
                    int sourceIndex = node.Value.Start + index - leftLength;
                    return GetSourceChar(node.Value.SourceId, sourceIndex).ToString();
                }
                else
                {
                    index -= leftLength + node.Value.Length;
                    node = node.Right;
                }
            }
            return String.Empty;
        }

        public int FindLineStartAtOrBefore(int position)
        {
            if (position < 0) position = 0;
            if (position > length) position = length;
            int cursor = position;
            int scanned = 0;
            const int scanSize = 512;
            const int maximumScan = 8192;
            while (cursor > 0 && scanned < maximumScan)
            {
                int start = Math.Max(0, cursor - Math.Min(scanSize, maximumScan - scanned));
                string part = GetText(start, cursor - start);
                int cr = part.LastIndexOf('\r');
                int lf = part.LastIndexOf('\n');
                int last = Math.Max(cr, lf);
                if (last >= 0) return start + last + 1;
                scanned += cursor - start;
                cursor = start;
            }
            return cursor;
        }

        public int FindLineStartAtOrAfter(int position)
        {
            if (position < 0) position = 0;
            if (position >= length) return length;
            int cursor = position;
            int scanned = 0;
            const int scanSize = 512;
            const int maximumScan = 8192;
            while (cursor < length && scanned < maximumScan)
            {
                int count = Math.Min(Math.Min(scanSize, maximumScan - scanned), length - cursor);
                string part = GetText(cursor, count);
                int cr = part.IndexOf('\r');
                int lf = part.IndexOf('\n');
                int first = cr < 0 ? lf : (lf < 0 ? cr : Math.Min(cr, lf));
                if (first >= 0) return cursor + first + 1;
                cursor += count;
                scanned += count;
            }
            return cursor;
        }

        public VirtualTextDocumentSnapshot CreateSnapshot()
        {
            List<Piece> pieceList = new List<Piece>();
            CollectPieces(root, pieceList);
            string[] added = new string[addedChunks.Count];
            for (int i = 0; i < addedChunks.Count; i++)
                added[i] = addedChunks[i].MakeSnapshot();
            return new VirtualTextDocumentSnapshot(originalText, added, pieceList.ToArray(), length);
        }

        private void Insert(int position, string text)
        {
            int sourceId = AppendAddedText(text);
            int sourceStart = activeAddedChunk.Length - text.Length;
            Node left;
            Node right;
            Split(root, position, out left, out right);

            Piece insertedPiece = new Piece(sourceId, sourceStart, text.Length);
            Piece boundary;
            left = RemoveLast(left, out boundary);
            if (boundary.Length > 0)
            {
                if (AreAdjacent(boundary, insertedPiece))
                {
                    insertedPiece.Start = boundary.Start;
                    insertedPiece.Length += boundary.Length;
                }
                else
                {
                    left = Merge(left, new Node(boundary, NextPriority()));
                }
            }

            right = RemoveFirst(right, out boundary);
            if (boundary.Length > 0)
            {
                if (AreAdjacent(insertedPiece, boundary))
                    insertedPiece.Length += boundary.Length;
                else
                    right = Merge(new Node(boundary, NextPriority()), right);
            }

            Node inserted = new Node(insertedPiece, NextPriority());
            root = Merge(Merge(left, inserted), right);
            length += text.Length;
        }

        private Node MergeAdjacent(Node left, Node right)
        {
            if (left == null) return right;
            if (right == null) return left;

            Piece last;
            Piece first;
            left = RemoveLast(left, out last);
            right = RemoveFirst(right, out first);
            if (AreAdjacent(last, first))
            {
                Piece combined = new Piece(last.SourceId, last.Start, last.Length + first.Length);
                return Merge(Merge(left, new Node(combined, NextPriority())), right);
            }

            left = Merge(left, new Node(last, NextPriority()));
            right = Merge(new Node(first, NextPriority()), right);
            return Merge(left, right);
        }

        private bool AreAdjacent(Piece left, Piece right)
        {
            return left.Length > 0 && right.Length > 0 &&
                   left.SourceId == right.SourceId &&
                   left.Start + left.Length == right.Start;
        }

        private Node RemoveLast(Node tree, out Piece removed)
        {
            if (tree == null)
            {
                removed = new Piece(0, 0, 0);
                return null;
            }
            if (tree.Right == null)
            {
                removed = tree.Value;
                return tree.Left;
            }
            tree.Right = RemoveLast(tree.Right, out removed);
            Update(tree);
            return tree;
        }

        private Node RemoveFirst(Node tree, out Piece removed)
        {
            if (tree == null)
            {
                removed = new Piece(0, 0, 0);
                return null;
            }
            if (tree.Left == null)
            {
                removed = tree.Value;
                return tree.Right;
            }
            tree.Left = RemoveFirst(tree.Left, out removed);
            Update(tree);
            return tree;
        }

        private int AppendAddedText(string text)
        {
            if (activeAddedChunk == null || activeAddedChunk.Length + text.Length > AddedChunkCapacity)
            {
                if (activeAddedChunk != null) activeAddedChunk.Seal();
                activeAddedChunk = new AddedChunk();
                addedChunks.Add(activeAddedChunk);
            }
            activeAddedChunk.Append(text);
            return addedChunks.Count - 1;
        }

        private void AppendRange(Node node, int nodeStart, int requestedStart, int requestedEnd, StringBuilder output)
        {
            if (node == null || requestedStart >= requestedEnd) return;
            int leftLength = GetLength(node.Left);
            int pieceStart = nodeStart + leftLength;
            int pieceEnd = pieceStart + node.Value.Length;

            if (requestedStart < pieceStart)
                AppendRange(node.Left, nodeStart, requestedStart, Math.Min(requestedEnd, pieceStart), output);

            if (requestedEnd > pieceStart && requestedStart < pieceEnd)
            {
                int from = Math.Max(requestedStart, pieceStart) - pieceStart;
                int to = Math.Min(requestedEnd, pieceEnd) - pieceStart;
                if (to > from)
                    AppendSourceText(node.Value.SourceId, node.Value.Start + from, to - from, output);
            }

            if (requestedEnd > pieceEnd)
                AppendRange(node.Right, pieceEnd, Math.Max(requestedStart, pieceEnd), requestedEnd, output);
        }

        private void AppendSourceText(int sourceId, int start, int count, StringBuilder output)
        {
            if (sourceId < 0)
                output.Append(originalText, start, count);
            else
                output.Append(addedChunks[sourceId].GetText(start, count));
        }

        private char GetSourceChar(int sourceId, int index)
        {
            return sourceId < 0 ? originalText[index] : addedChunks[sourceId].GetChar(index);
        }

        private void Split(Node tree, int position, out Node left, out Node right)
        {
            if (tree == null)
            {
                left = null;
                right = null;
                return;
            }
            if (position <= 0)
            {
                left = null;
                right = tree;
                return;
            }
            if (position >= GetLength(tree))
            {
                left = tree;
                right = null;
                return;
            }

            int leftLength = GetLength(tree.Left);
            int pieceEnd = leftLength + tree.Value.Length;
            if (position < leftLength)
            {
                Node splitLeft;
                Node splitRight;
                Split(tree.Left, position, out splitLeft, out splitRight);
                tree.Left = splitRight;
                Update(tree);
                left = splitLeft;
                right = tree;
                return;
            }
            if (position > pieceEnd)
            {
                Node splitLeft;
                Node splitRight;
                Split(tree.Right, position - pieceEnd, out splitLeft, out splitRight);
                tree.Right = splitLeft;
                Update(tree);
                left = tree;
                right = splitRight;
                return;
            }
            if (position == leftLength)
            {
                left = tree.Left;
                tree.Left = null;
                Update(tree);
                right = tree;
                return;
            }
            if (position == pieceEnd)
            {
                right = tree.Right;
                tree.Right = null;
                Update(tree);
                left = tree;
                return;
            }

            // The split falls inside this piece. Turn it into two leaf pieces;
            // Merge reconnects the old left/right subtrees while preserving heap order.
            int firstLength = position - leftLength;
            Piece oldPiece = tree.Value;
            Node oldLeft = tree.Left;
            Node oldRight = tree.Right;
            tree.Left = null;
            tree.Right = null;
            Node first = new Node(new Piece(oldPiece.SourceId, oldPiece.Start, firstLength), NextPriority());
            Node second = new Node(new Piece(oldPiece.SourceId, oldPiece.Start + firstLength, oldPiece.Length - firstLength), NextPriority());
            left = Merge(oldLeft, first);
            right = Merge(second, oldRight);
        }

        private Node Merge(Node left, Node right)
        {
            if (left == null) return right;
            if (right == null) return left;
            if (left.Priority <= right.Priority)
            {
                left.Right = Merge(left.Right, right);
                Update(left);
                return left;
            }
            right.Left = Merge(left, right.Left);
            Update(right);
            return right;
        }

        private void CollectPieces(Node node, List<Piece> output)
        {
            if (node == null) return;
            CollectPieces(node.Left, output);
            output.Add(node.Value);
            CollectPieces(node.Right, output);
        }

        private uint NextPriority()
        {
            // Small fast xorshift generator; no shared/global Random is required.
            uint value = prioritySeed;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            prioritySeed = value == 0 ? 0xA341316Cu : value;
            return prioritySeed;
        }

        private static int GetLength(Node node)
        {
            return node == null ? 0 : node.TotalLength;
        }

        private static void Update(Node node)
        {
            if (node != null)
                node.TotalLength = GetLength(node.Left) + node.Value.Length + GetLength(node.Right);
        }

        internal sealed class VirtualTextDocumentSnapshot
        {
            private readonly string original;
            private readonly string[] added;
            private readonly Piece[] pieces;
            public int Length { get; private set; }

            internal VirtualTextDocumentSnapshot(string originalText, string[] addedText, Piece[] snapshotPieces, int textLength)
            {
                original = originalText;
                added = addedText;
                pieces = snapshotPieces;
                Length = textLength;
            }

            internal sealed class MarkdownHeading
            {
                public int Position;
                public int Level;
                public string Title;
            }

            // Scans piece sources directly. It does not materialize the whole
            // document as one giant string just to populate the outline panel.
            public List<MarkdownHeading> GetMarkdownHeadings()
            {
                List<MarkdownHeading> result = new List<MarkdownHeading>();
                StringBuilder title = new StringBuilder(128);
                int position = 0;
                int lineStart = 0;
                int level = 0;
                int leadingSpaces = 0;
                bool hashSequence = false;
                bool inTitle = false;
                bool invalid = false;

                for (int p = 0; p < pieces.Length; p++)
                {
                    Piece piece = pieces[p];
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    int end = piece.Start + piece.Length;
                    for (int i = piece.Start; i < end; i++, position++)
                    {
                        char c = source[i];
                        if (c == '\r' || c == '\n')
                        {
                            if (!invalid && inTitle && title.Length > 0)
                                result.Add(new MarkdownHeading { Position = lineStart, Level = level, Title = title.ToString().Trim() });
                            lineStart = position + 1;
                            level = 0;
                            leadingSpaces = 0;
                            hashSequence = false;
                            inTitle = false;
                            invalid = false;
                            title.Length = 0;
                            continue;
                        }

                        if (invalid) continue;
                        if (inTitle)
                        {
                            if (title.Length < 256) title.Append(c);
                            continue;
                        }

                        if (level == 0 && !hashSequence)
                        {
                            if (c == ' ' || c == '\t')
                            {
                                leadingSpaces++;
                                if (leadingSpaces > 3) invalid = true;
                            }
                            else if (c == '#')
                            {
                                hashSequence = true;
                                level = 1;
                            }
                            else invalid = true;
                        }
                        else
                        {
                            if (c == '#' && level < 6) level++;
                            else if (Char.IsWhiteSpace(c)) inTitle = true;
                            else invalid = true;
                        }
                    }
                }

                if (!invalid && inTitle && title.Length > 0)
                    result.Add(new MarkdownHeading { Position = lineStart, Level = level, Title = title.ToString().Trim() });
                return result;
            }

            // Compatibility overload. The character parameter is intentionally not
            // a hard limit: sentence integrity has priority over exact page size.
            public List<int> GetPageStartsByWordCount(int wordsPerPage, int maximumPageCharacters)
            {
                return GetPageStartsByWordCount(wordsPerPage);
            }

            // Page size is a target, not a hard boundary. A page break is emitted
            // only at the first character of a new sentence, so a sentence remains
            // intact even when it makes the page exceed the configured word count.
            // Dotted initials, decimals, and common abbreviations are kept together.
            public List<int> GetPageStartsByWordCount(int wordsPerPage)
            {
                List<int> starts = new List<int>();
                starts.Add(0);
                if (Length <= 0) return starts;
                if (wordsPerPage < 1) wordsPerPage = 1000;

                int wordsOnPage = 0;
                int position = 0;
                bool inWord = false;
                bool sentenceCandidate = false;
                bool whitespaceAfterSentence = false;
                StringBuilder lastToken = new StringBuilder(40);

                for (int p = 0; p < pieces.Length; p++)
                {
                    Piece piece = pieces[p];
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    int end = piece.Start + piece.Length;

                    for (int i = piece.Start; i < end; i++, position++)
                    {
                        char c = source[i];
                        bool whitespace = Char.IsWhiteSpace(c);

                        if (sentenceCandidate)
                        {
                            if (IsSentenceClosingCharacter(c) || IsSentenceTerminator(c))
                            {
                                if (!whitespace && lastToken.Length < 64) lastToken.Append(c);
                                continue;
                            }
                            if (whitespace)
                            {
                                whitespaceAfterSentence = true;
                                inWord = false;
                                continue;
                            }

                            if (whitespaceAfterSentence)
                            {
                                if (wordsOnPage >= wordsPerPage && !IsCommonAbbreviation(lastToken.ToString()))
                                {
                                    AddPageStart(starts, position, Length);
                                    wordsOnPage = 0;
                                }
                                sentenceCandidate = false;
                                whitespaceAfterSentence = false;
                                lastToken.Length = 0;
                                inWord = false;
                            }
                            else
                            {
                                // A period followed immediately by a letter/digit is
                                // internal punctuation (decimal, domain, abbreviation).
                                // Keep the current word intact and continue scanning.
                                sentenceCandidate = false;
                            }
                        }

                        if (whitespace)
                        {
                            inWord = false;
                            if (!sentenceCandidate) lastToken.Length = 0;
                            continue;
                        }

                        if (!inWord)
                        {
                            wordsOnPage++;
                            inWord = true;
                            if (!sentenceCandidate) lastToken.Length = 0;
                        }
                        if (lastToken.Length < 64) lastToken.Append(c);
                        if (IsSentenceTerminator(c))
                            sentenceCandidate = true;
                    }
                }

                return starts;
            }

            // Screen pagination estimates visual line wrapping from the current
            // editor viewport and font metrics. Page starts are still inserted only
            // at sentence/paragraph boundaries; no characters are inserted.
            public List<int> GetPageStartsByLineCount(int linesPerPage, int charactersPerLine)
            {
                List<int> starts = new List<int>();
                starts.Add(0);
                if (Length <= 0) return starts;
                if (linesPerPage < 1) linesPerPage = 24;
                if (charactersPerLine < 8) charactersPerLine = 80;

                int linesOnPage = 0;
                int column = 0;
                int position = 0;
                bool sentenceCandidate = false;
                bool whitespaceAfterSentence = false;
                bool previousWasCarriageReturn = false;
                StringBuilder lastToken = new StringBuilder(40);

                for (int pieceIndex = 0; pieceIndex < pieces.Length; pieceIndex++)
                {
                    Piece piece = pieces[pieceIndex];
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    int end = piece.Start + piece.Length;

                    for (int i = piece.Start; i < end; i++, position++)
                    {
                        char c = source[i];
                        bool isNewLine = c == '\r' || c == '\n';
                        bool whitespace = Char.IsWhiteSpace(c);

                        if (sentenceCandidate)
                        {
                            if (IsSentenceClosingCharacter(c) || IsSentenceTerminator(c))
                            {
                                if (!whitespace && lastToken.Length < 64) lastToken.Append(c);
                            }
                            else if (whitespace)
                            {
                                whitespaceAfterSentence = true;
                            }
                            else if (whitespaceAfterSentence)
                            {
                                if (linesOnPage >= linesPerPage && !IsCommonAbbreviation(lastToken.ToString()))
                                {
                                    AddPageStart(starts, position, Length);
                                    linesOnPage = 0;
                                    column = 0;
                                }
                                sentenceCandidate = false;
                                whitespaceAfterSentence = false;
                                lastToken.Length = 0;
                            }
                            else
                                sentenceCandidate = false;
                        }

                        if (isNewLine)
                        {
                            if (c == '\r')
                            {
                                linesOnPage++;
                                previousWasCarriageReturn = true;
                            }
                            else if (!previousWasCarriageReturn)
                            {
                                linesOnPage++;
                            }
                            previousWasCarriageReturn = false;
                            column = 0;
                            continue;
                        }
                        previousWasCarriageReturn = false;

                        if (whitespace)
                        {
                            int whitespaceWidth = c == '\t' ? 4 - (column % 4) : 1;
                            column += whitespaceWidth;
                            if (column >= charactersPerLine)
                            {
                                linesOnPage++;
                                column = 0;
                            }
                            continue;
                        }

                        int glyphWidth = IsWidePageCharacter(c) ? 2 : 1;
                        column += glyphWidth;
                        if (column > charactersPerLine)
                        {
                            linesOnPage++;
                            column = glyphWidth;
                        }

                        if (lastToken.Length < 64) lastToken.Append(c);
                        if (IsSentenceTerminator(c)) sentenceCandidate = true;
                    }
                }

                return starts;
            }

            private static bool IsSentenceTerminator(char c)
            {
                return c == '.' || c == '!' || c == '?' || c == '…' || c == '。' || c == '！' || c == '？';
            }

            private static bool IsSentenceClosingCharacter(char c)
            {
                return c == '"' || c == '\'' || c == '»' || c == '”' ||
                       c == '’' || c == ')' || c == ']' || c == '}';
            }

            private static bool IsCommonAbbreviation(string token)
            {
                if (String.IsNullOrEmpty(token)) return false;
                string value = token.TrimEnd('.', '!', '?', '…', '"', '\'', '»', '”', '’', ')', ']', '}').ToLowerInvariant();
                if (value.Length == 1 && token.Length > 0 && Char.IsUpper(token[0])) return true; // initials
                if (value.Length == 3 && value[1] == '.' && token.Length > 0 && Char.IsUpper(token[0])) return true; // two initials
                // Common dotted initialisms (U.S., U.S.A., etc.) are not sentence ends.
                if (value.Length >= 3 && value.Length <= 15 && (value.Length % 2) == 1)
                {
                    bool dottedInitialism = true;
                    for (int i = 0; i < value.Length; i++)
                    {
                        if ((i % 2) == 0)
                        {
                            if (!Char.IsLetter(value[i])) { dottedInitialism = false; break; }
                        }
                        else if (value[i] != '.') { dottedInitialism = false; break; }
                    }
                    if (dottedInitialism) return true;
                }
                return value == "т" || value == "т.д" || value == "т.п" || value == "т.е" ||
                       value == "т.к" || value == "г" || value == "гг" || value == "ул" ||
                       value == "д" || value == "им" || value == "см" || value == "стр" ||
                       value == "рис" || value == "др" || value == "проф" || value == "акад" || value == "etc" || value == "approx" ||
                       value == "кв" || value == "тыс" || value == "млн" || value == "руб" ||
                       value == "обл" || value == "пер" || value == "пос" || value == "наб" ||
                       value == "mr" || value == "mrs" || value == "ms" || value == "dr" ||
                       value == "prof" || value == "e.g" || value == "i.e";
            }

            private static void AddPageStart(List<int> starts, int position, int documentLength)
            {
                if (position <= 0 || position >= documentLength) return;
                if (starts[starts.Count - 1] != position) starts.Add(position);
            }

            private static bool IsWidePageCharacter(char value)
            {
                return (value >= 0x2E80 && value <= 0xA4CF) ||
                       (value >= 0xAC00 && value <= 0xD7AF) ||
                       (value >= 0xF900 && value <= 0xFAFF) ||
                       (value >= 0xFE30 && value <= 0xFE6F) ||
                       (value >= 0xFF00 && value <= 0xFFEF);
            }

            public string ToText()
            {
                if (Length == 0) return String.Empty;
                StringBuilder builder = new StringBuilder(Length);
                for (int i = 0; i < pieces.Length; i++)
                {
                    Piece piece = pieces[i];
                    if (piece.Length <= 0) continue;
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    builder.Append(source, piece.Start, piece.Length);
                }
                return builder.ToString();
            }

            public string ToWindowsLineEndings()
            {
                if (Length == 0) return String.Empty;
                StringBuilder builder = new StringBuilder(Length + 128);
                bool skipNextLineFeed = false;
                for (int p = 0; p < pieces.Length; p++)
                {
                    Piece piece = pieces[p];
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    int end = piece.Start + piece.Length;
                    for (int i = piece.Start; i < end; i++)
                    {
                        char c = source[i];
                        if (skipNextLineFeed && c == '\n')
                        {
                            skipNextLineFeed = false;
                            continue;
                        }
                        skipNextLineFeed = false;
                        if (c == '\r')
                        {
                            builder.Append("\r\n");
                            skipNextLineFeed = true;
                        }
                        else if (c == '\n')
                        {
                            builder.Append("\r\n");
                        }
                        else
                        {
                            builder.Append(c);
                        }
                    }
                }
                return builder.ToString();
            }

            public async Task WriteToFileAsync(StorageFile file)
            {
                if (file == null) throw new ArgumentNullException("file");

                using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                {
                    stream.Size = 0;
                    using (IOutputStream output = stream.GetOutputStreamAt(0))
                    using (DataWriter writer = new DataWriter(output))
                    {
                        writer.UnicodeEncoding = Windows.Storage.Streams.UnicodeEncoding.Utf8;
                        StringBuilder buffer = new StringBuilder(4096);
                        bool skipNextLineFeed = false;

                        for (int p = 0; p < pieces.Length; p++)
                        {
                            Piece piece = pieces[p];
                            string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                            int end = piece.Start + piece.Length;
                            for (int i = piece.Start; i < end; i++)
                            {
                                char c = source[i];
                                if (skipNextLineFeed && c == '\n')
                                {
                                    skipNextLineFeed = false;
                                    continue;
                                }
                                skipNextLineFeed = false;
                                if (c == '\r')
                                {
                                    buffer.Append("\r\n");
                                    skipNextLineFeed = true;
                                }
                                else if (c == '\n')
                                {
                                    buffer.Append("\r\n");
                                }
                                else
                                {
                                    buffer.Append(c);
                                }

                                if (buffer.Length >= 4096 && !Char.IsHighSurrogate(buffer[buffer.Length - 1]))
                                    await FlushBufferAsync(writer, buffer);
                            }
                        }

                        await FlushBufferAsync(writer, buffer);
                        await writer.FlushAsync();
                    }
                }
            }

            private static async Task FlushBufferAsync(DataWriter writer, StringBuilder buffer)
            {
                if (buffer.Length == 0) return;
                writer.WriteString(buffer.ToString());
                await writer.StoreAsync();
                buffer.Clear();
            }

            public int CountWords()
            {
                int count = 0;
                bool inWord = false;
                for (int p = 0; p < pieces.Length; p++)
                {
                    Piece piece = pieces[p];
                    string source = piece.SourceId < 0 ? original : added[piece.SourceId];
                    int end = piece.Start + piece.Length;
                    for (int i = piece.Start; i < end; i++)
                    {
                        char c = source[i];
                        if (Char.IsWhiteSpace(c)) inWord = false;
                        else if (!inWord) { inWord = true; count++; }
                    }
                }
                return count;
            }
        }
    }
}
