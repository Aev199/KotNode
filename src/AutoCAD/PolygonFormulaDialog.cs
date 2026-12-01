using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using KotNode.Core;
using ModelJson=KotNode.Core.Json;

namespace KotNode.AutoCAD
{
    // Edits a detached binding; the owner commits it only after OK.
    internal sealed class PolygonFormulaDialog : Form
    {
        readonly AssemblyMark snapshot;
        readonly PolygonBinding original;
        readonly DataGridView vertices=new DataGridView
        {
            Name="ContourVertices",Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,
            RowHeadersVisible=false,AllowUserToResizeRows=false,BackgroundColor=Color.White
        };
        public PolygonBinding Binding { get; private set; }

        public PolygonFormulaDialog(AssemblyMark mark,Guid partId)
        {
            snapshot=ModelJson.Copy(mark);
            var part=snapshot.Parts.Single(p=>p.Id==partId);
            if(part.Kind!=PartKind.PolygonPlate)throw new InvalidOperationException("Выберите контурный лист.");
            original=ModelJson.Copy(snapshot.PolygonBindings?.SingleOrDefault(b=>b.PartId==partId)
                ??new PolygonBinding{PartId=partId});
            if(original.Outer==null||original.Outer.Count==0)
                original.Outer=part.PolygonPlate.Outer.Select(p=>new VertexExpr
                {ExprX=p.X.ToString("R",CultureInfo.InvariantCulture),ExprY=p.Y.ToString("R",CultureInfo.InvariantCulture)}).ToList();

            AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("Segoe UI",9f);
            Text="Формулы контура — "+part.Name;Width=850;Height=540;MinimumSize=new Size(700,400);
            StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
            var help=new Label{Dock=DockStyle.Top,Height=90,Padding=new Padding(8),Text=
                "X и Y заданы в локальных осях листа, в миллиметрах. Вводите числа или формулы параметров узла.\n"+
                "Порядок и количество вершин сохраняются: это сохраняет привязки к кромкам.\n"+
                "sin / cos / tan принимают градусы. «Проверить» показывает координаты при текущих параметрах.\n"+
                "Отверстия, их формулы и обработки углов сохраняются; здесь редактируется только внешний контур."};
            vertices.Columns.Add("Index","Вершина");vertices.Columns.Add("X","X — формула");vertices.Columns.Add("Y","Y — формула");
            vertices.Columns.Add("ValueX","X, мм");vertices.Columns.Add("ValueY","Y, мм");
            int[] widths={75,240,240,105,105};
            for(int i=0;i<vertices.Columns.Count;i++)
            {vertices.Columns[i].Width=widths[i];vertices.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
            vertices.Columns[0].ReadOnly=true;vertices.Columns[3].ReadOnly=true;vertices.Columns[4].ReadOnly=true;
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Padding=new Padding(6)};
            var ok=new Button{Name="AcceptContour",Text="Сохранить формулы",AutoSize=true};
            var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,AutoSize=true};
            var preview=new Button{Name="CheckContour",Text="Проверить",AutoSize=true};
            ok.Click+=(s,e)=>ShowError(()=>{Binding=ValidateDraft();DialogResult=DialogResult.OK;Close();});
            preview.Click+=(s,e)=>ShowError(()=>ValidateDraft());
            footer.Controls.Add(ok);footer.Controls.Add(cancel);footer.Controls.Add(preview);
            Controls.Add(vertices);Controls.Add(help);Controls.Add(footer);AcceptButton=ok;CancelButton=cancel;
            KnotTheme.Surface(this);KnotTheme.Primary(ok);
        }
        protected override void OnLoad(EventArgs e)
        {
            foreach(var v in original.Outer)vertices.Rows.Add(vertices.Rows.Count+1,v.ExprX,v.ExprY);
            base.OnLoad(e);
        }
        void ShowError(Action action)
        {
            try{action();}
            catch(Exception ex){MessageBox.Show(this,ex.Message,"Ошибка контура",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        internal PolygonBinding ValidateDraft()
        {
            vertices.EndEdit();
            var candidate=ModelJson.Copy(original);
            candidate.Outer=new List<VertexExpr>();
            foreach(DataGridViewRow row in vertices.Rows)
            {
                var x=Convert.ToString(row.Cells[1].Value)?.Trim();
                var y=Convert.ToString(row.Cells[2].Value)?.Trim();
                if(string.IsNullOrWhiteSpace(x)||string.IsNullOrWhiteSpace(y))
                    throw new InvalidOperationException("Заполните обе координаты вершины "+(row.Index+1)+".");
                candidate.Outer.Add(new VertexExpr{ExprX=x,ExprY=y});
            }
            var preview=ModelJson.Copy(snapshot);
            if(preview.PolygonBindings==null)preview.PolygonBindings=new List<PolygonBinding>();
            preview.PolygonBindings.RemoveAll(b=>b.PartId==candidate.PartId);
            preview.PolygonBindings.Add(candidate);
            ParametricEngine.Solve(preview);
            var points=preview.Parts.Single(p=>p.Id==candidate.PartId).PolygonPlate.Outer;
            for(int i=0;i<points.Count;i++)
            {vertices.Rows[i].Cells[3].Value=points[i].X.ToString("0.###",CultureInfo.InvariantCulture);vertices.Rows[i].Cells[4].Value=points[i].Y.ToString("0.###",CultureInfo.InvariantCulture);}
            return candidate;
        }
    }
}
