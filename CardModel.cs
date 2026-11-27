using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace UsageBar
{
    // One value column on the meter, such as "agents" or "7d". Widths are in card units (96 DPI).
    internal sealed class CardColumn
    {
        public static readonly CardColumn FiveHour = new CardColumn("5h", 13, 37);
        public static readonly CardColumn Agents = new CardColumn("agents", 27, 15);
        public static readonly CardColumn Weekly = new CardColumn("7d", 13, 37);

        public readonly string Label;
        public readonly float LabelWidth;
        public readonly float ValueWidth;

        private CardColumn(string label, float labelWidth, float valueWidth)
        {
            Label = label;
            LabelWidth = labelWidth;
            ValueWidth = valueWidth;
        }
    }

    // One tool on the meter, with a value for each visible column.
    internal sealed class CardRow
    {
        public static readonly Color CodexColor = Color.FromArgb(174, 162, 250);
        public static readonly Color ClaudeColor = Color.FromArgb(244, 166, 121);

        public readonly string Name;
        public readonly Color Color;
        public readonly string[] Values;

        public CardRow(string name, Color color, params string[] values)
        {
            Name = name;
            Color = color;
            Values = values;
        }
    }

    // What the meter shows: the visible tools (rows) and the visible values (columns).
    internal sealed class CardModel
    {
        // Full layout: dot and tool name, then a label and value per column.
        internal const float NameBlock = 58;
        internal const float ColumnGap = 2;
        internal const float RightMargin = 4;
        // Compact layout: column labels in a header row, names in color, values right-aligned.
        internal const float CompactNameBlock = 39;
        internal const float CompactColumn = 34;
        internal const float CompactMargin = 6;
        internal const int TwoRowHeight = 39;
        internal const int OneRowHeight = 26;

        public readonly List<CardColumn> Columns = new List<CardColumn>();
        public readonly List<CardRow> Rows = new List<CardRow>();

        public int FullWidth
        {
            get
            {
                float width = NameBlock + RightMargin + ColumnGap * Math.Max(0, Columns.Count - 1);
                foreach (CardColumn column in Columns) width += column.LabelWidth + column.ValueWidth;
                return (int)Math.Ceiling(width);
            }
        }

        public int MinimumWidth
        {
            get { return (int)Math.Ceiling(CompactNameBlock + CompactColumn * Columns.Count + CompactMargin); }
        }

        public int Height
        {
            get { return Rows.Count > 1 ? TwoRowHeight : OneRowHeight; }
        }

        public bool IsEmpty
        {
            get { return Rows.Count == 0 || Columns.Count == 0; }
        }

        // Changes whenever anything drawn on the card changes.
        public string Signature
        {
            get
            {
                var text = new StringBuilder();
                foreach (CardColumn column in Columns) text.Append(column.Label).Append('|');
                foreach (CardRow row in Rows)
                {
                    text.Append('\n').Append(row.Name);
                    foreach (string value in row.Values) text.Append('|').Append(value);
                }
                return text.ToString();
            }
        }
    }
}
