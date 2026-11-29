using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace UsageBar
{
    // One value column on the meter, such as "agents" or "7d". Widths are in card units (96 DPI).
    internal sealed class CardColumn
    {
        // The 5h and 7d labels are wide enough for a reset countdown such as "47h" or "59m".
        public static readonly CardColumn FiveHour = new CardColumn("5h", 19, 37);
        public static readonly CardColumn Agents = new CardColumn("agents", 27, 15);
        public static readonly CardColumn Weekly = new CardColumn("7d", 19, 37);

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
        // Optional per-cell labels, such as a reset countdown. A null entry uses the column's label.
        public string[] Labels;

        public CardRow(string name, Color color, params string[] values)
        {
            Name = name;
            Color = color;
            Values = values;
        }

        public string Label(int column, CardColumn spec)
        {
            return Labels != null && column < Labels.Length && Labels[column] != null ? Labels[column] : spec.Label;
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

        // The compact layout has one header row, so a per-row label (a reset countdown) can only go there
        // when every row agrees. Otherwise the header keeps the column's own label.
        public string HeaderLabel(int column)
        {
            CardColumn spec = Columns[column];
            string shared = null;
            foreach (CardRow row in Rows)
            {
                string label = row.Label(column, spec);
                if (shared == null) shared = label;
                else if (shared != label) return spec.Label;
            }
            return shared ?? spec.Label;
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
                    if (row.Labels != null) foreach (string label in row.Labels) text.Append('#').Append(label);
                }
                return text.ToString();
            }
        }
    }
}
