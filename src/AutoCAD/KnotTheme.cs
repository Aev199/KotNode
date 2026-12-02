using System.Drawing;
using System.Windows.Forms;

namespace KotNode.AutoCAD
{
    // Engineering Design System 1.0. WinForms fonts are in points, not CSS px.
    // Keep native AutoCAD palette input and modal button semantics untouched.
    internal static class KnotTheme
    {
        internal static readonly Color Page = Color.FromArgb(0xF3,0xF5,0xF6);
        internal static readonly Color Panel = Color.White;
        internal static readonly Color Section = Color.FromArgb(0xED,0xF1,0xF2);
        internal static readonly Color Border = Color.FromArgb(0xC8,0xD1,0xD5);
        internal static readonly Color Text = Color.FromArgb(0x26,0x32,0x38);
        internal static readonly Color Muted = Color.FromArgb(0x45,0x5A,0x64);
        internal static readonly Color Accent = Color.FromArgb(0x27,0x6F,0x9F);
        internal static readonly Color Selection = Color.FromArgb(0xE6,0xF0,0xF6);

        internal static void Grid(DataGridView grid)
        {
            if(SystemInformation.HighContrast)return;
            grid.EnableHeadersVisualStyles=false;
            grid.BackgroundColor=Panel;
            grid.GridColor=Border;
            grid.BorderStyle=BorderStyle.FixedSingle;
            grid.ColumnHeadersDefaultCellStyle.BackColor=Section;
            grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Section;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor=Muted;
            grid.DefaultCellStyle.BackColor=Panel;
            grid.DefaultCellStyle.ForeColor=Text;
            grid.DefaultCellStyle.SelectionBackColor=Selection;
            grid.DefaultCellStyle.SelectionForeColor=Text;
            // Retain explicit per-cell status colors, read-only flags, widths and editing behavior.
            grid.RowTemplate.Height=28;
            grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        }

        internal static void Surface(Control root)
        {
            if(SystemInformation.HighContrast)return;
            root.BackColor=Page;
            root.ForeColor=Text;
            foreach(Control child in root.Controls) ApplyChild(child);
        }

        static void ApplyChild(Control control)
        {
            if(control is DataGridView grid){Grid(grid);return;}
            if(control is TabPage){control.BackColor=Panel;control.ForeColor=Text;}
            else if(control is TreeView){control.BackColor=Panel;control.ForeColor=Text;}
            foreach(Control child in control.Controls)ApplyChild(child);
        }

        internal static void Primary(Button button)
        {
            if(SystemInformation.HighContrast)return;
            button.FlatStyle=FlatStyle.Flat;
            button.UseVisualStyleBackColor=false;
            button.BackColor=Accent;
            button.ForeColor=Color.White;
            button.FlatAppearance.BorderColor=Accent;
            button.FlatAppearance.MouseOverBackColor=Color.FromArgb(0x21,0x68,0x97);
            button.FlatAppearance.MouseDownBackColor=Color.FromArgb(0x1D,0x5C,0x86);
        }
    }
}
