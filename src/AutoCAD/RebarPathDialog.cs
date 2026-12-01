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
    internal sealed class RebarPathDialog : Form
    {
        readonly AssemblyMark snapshot;
        readonly RebarPathBinding original;
        readonly ComboBox profile=new ComboBox{Name="BendProfile",DropDownStyle=ComboBoxStyle.DropDownList,Width=290};
        readonly DataGridView points=Grid("RebarPoints");
        readonly DataGridView bends=Grid("RebarMandrels");
        public RebarPathBinding Binding { get; private set; }
        static DataGridView Grid(string name)=>new DataGridView
        {
            Name=name,Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.None,AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.None,
            RowHeadersVisible=false,AllowUserToResizeRows=false,BackgroundColor=Color.White
        };
        static string N(double value)=>value.ToString("R",CultureInfo.InvariantCulture);
        static void Columns(DataGridView grid,string[] names,int[] widths)
        {
            for(int i=0;i<names.Length;i++)
            {grid.Columns.Add("C"+i,names[i]);grid.Columns[i].Width=widths[i];grid.Columns[i].SortMode=DataGridViewColumnSortMode.NotSortable;}
            grid.Columns[0].ReadOnly=true;
        }
        public RebarPathDialog(AssemblyMark mark,Guid partId)
        {
            snapshot=ModelJson.Copy(mark);
            var part=snapshot.Parts.Single(p=>p.Id==partId);
            if(part.Kind!=PartKind.Rebar)throw new InvalidOperationException("Выберите арматурный стержень.");
            original=ModelJson.Copy(snapshot.RebarBindings?.SingleOrDefault(b=>b.PartId==partId)??new RebarPathBinding
            {
                PartId=partId,
                Profile=(part.Material??"").Contains("240")?RebarBendProfile.Smooth:RebarBendProfile.Periodic,
                Points=part.Rebar.Points.Select(p=>new RebarPointExpr{X=N(p.X),Y=N(p.Y),Z=N(p.Z)}).ToList(),
                MandrelDiameters=part.Rebar.BendRadii.Select(r=>N(Math.Max(0,2*r-part.Rebar.Diameter))).ToList()
            });
            AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("Segoe UI",9f);Text="Формулы оси — "+part.Name;
            Width=1010;Height=650;MinimumSize=new Size(800,510);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;
            var help=new Label{Dock=DockStyle.Top,Height=105,Padding=new Padding(8),Text=
                "Точки — пересечения прямых участков оси, координаты в локальных X/Y/Z детали (мм). sin/cos/tan — в градусах.\n"+
                "Внутренние вершины скругляются на оправках. Вводится ДИАМЕТР оправки; R оси = (D оправки + d стержня) / 2.\n"+
                "Проверка минимума: "+RebarPathFormulas.Standard+". Профиль выберите по проекту.\n"+
                "Гладкий: 2,5d при d<20; 4d при d≥20. Периодический: 5d при d<20; 8d при d≥20.\n"+
                "Это проверка загиба по СП; класс стали, сварка по ГОСТ 14098 и анкеровка требуют отдельных проектных проверок."};
            var profileBar=new FlowLayoutPanel{Dock=DockStyle.Top,Height=36,Padding=new Padding(6)};
            profileBar.Controls.Add(new Label{Text="Профиль по СП:",AutoSize=true,Margin=new Padding(3,6,3,3)});
            profile.Items.AddRange(new object[]{"Гладкий стержень","Периодический профиль"});profile.SelectedIndex=(int)original.Profile;
            profileBar.Controls.Add(profile);
            Columns(points,new[]{"Точка","X — формула","Y — формула","Z — формула","X, мм","Y, мм","Z, мм"},new[]{55,205,205,205,90,90,90});
            for(int i=4;i<7;i++)points.Columns[i].ReadOnly=true;
            Columns(bends,new[]{"Гиб в точке","D оправки — формула","D, мм","R оси, мм","D минимум по СП, мм"},new[]{95,270,120,120,200});
            for(int i=2;i<5;i++)bends.Columns[i].ReadOnly=true;
            var split=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};
            split.RowStyles.Add(new RowStyle(SizeType.Percent,60));split.RowStyles.Add(new RowStyle(SizeType.Percent,40));
            split.Controls.Add(points,0,0);split.Controls.Add(bends,0,1);
            var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=44,FlowDirection=FlowDirection.RightToLeft,WrapContents=false,Padding=new Padding(6)};
            var ok=new Button{Name="AcceptRebarPath",Text="Сохранить формулы",AutoSize=true};
            var cancel=new Button{Text="Отмена",DialogResult=DialogResult.Cancel,AutoSize=true};
            var check=new Button{Text="Проверить",AutoSize=true};
            ok.Click+=(s,e)=>ShowError(()=>{Binding=ValidateDraft();DialogResult=DialogResult.OK;Close();});
            check.Click+=(s,e)=>ShowError(()=>ValidateDraft());
            footer.Controls.Add(ok);footer.Controls.Add(cancel);footer.Controls.Add(check);
            Controls.Add(split);Controls.Add(profileBar);Controls.Add(help);Controls.Add(footer);AcceptButton=ok;CancelButton=cancel;
            KnotTheme.Surface(this);KnotTheme.Primary(ok);
        }
        protected override void OnLoad(EventArgs e)
        {
            foreach(var p in original.Points)points.Rows.Add(points.Rows.Count+1,p.X,p.Y,p.Z);
            for(int i=0;i<original.MandrelDiameters.Count;i++)bends.Rows.Add(i+2,original.MandrelDiameters[i]);
            base.OnLoad(e);
        }
        void ShowError(Action action)
        {
            try{action();}
            catch(Exception ex){MessageBox.Show(this,ex.Message,"Ось стержня",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
        static string Expr(DataGridViewRow row,int column)
        {
            var value=Convert.ToString(row.Cells[column].Value)?.Trim();
            if(string.IsNullOrWhiteSpace(value))throw new InvalidOperationException("Заполните формулы в строке "+(row.Index+1)+".");
            return value;
        }
        internal RebarPathBinding ValidateDraft()
        {
            points.EndEdit();bends.EndEdit();
            if(profile.SelectedIndex<0)throw new InvalidOperationException("Выберите профиль арматуры.");
            var candidate=ModelJson.Copy(original);candidate.Profile=(RebarBendProfile)profile.SelectedIndex;
            candidate.Points=points.Rows.Cast<DataGridViewRow>().Select(r=>new RebarPointExpr{X=Expr(r,1),Y=Expr(r,2),Z=Expr(r,3)}).ToList();
            candidate.MandrelDiameters=bends.Rows.Cast<DataGridViewRow>().Select(r=>Expr(r,1)).ToList();
            var preview=ModelJson.Copy(snapshot);
            if(preview.RebarBindings==null)preview.RebarBindings=new List<RebarPathBinding>();
            preview.RebarBindings.RemoveAll(b=>b.PartId==candidate.PartId);preview.RebarBindings.Add(candidate);
            ParametricEngine.Solve(preview);
            var shape=preview.Parts.Single(p=>p.Id==candidate.PartId).Rebar;
            for(int i=0;i<shape.Points.Count;i++)
            {var p=shape.Points[i];points.Rows[i].Cells[4].Value=N(p.X);points.Rows[i].Cells[5].Value=N(p.Y);points.Rows[i].Cells[6].Value=N(p.Z);}
            for(int i=0;i<shape.BendRadii.Count;i++)
            {
                bends.Rows[i].Cells[2].Value=N(2*shape.BendRadii[i]-shape.Diameter);
                bends.Rows[i].Cells[3].Value=N(shape.BendRadii[i]);
                bends.Rows[i].Cells[4].Value=N(RebarPathFormulas.MinimumMandrel(shape.Diameter,candidate.Profile));
            }
            return candidate;
        }
    }
}
