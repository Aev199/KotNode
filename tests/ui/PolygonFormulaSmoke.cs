using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using KotNode.AutoCAD;
using KotNode.Core;

static class PolygonFormulaSmoke
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS contour editor: "+message);}
    public static void Run()
    {
        var mark=new AssemblyMark();
        var part=new PartDefinition{Name="Ребро",Position="20",Kind=PartKind.PolygonPlate,
            PolygonPlate=new PolygonPlateShape{Thickness=20,Outer=new List<Point2>{new Point2(0,0),new Point2(1300,0),new Point2(1300,690),new Point2(550,952)},
                RoundHoles=new List<RoundHole>{new RoundHole{Center=new Point2(1000,100),Radius=10}},
                Corners=new List<PlateCorner>{new PlateCorner{VertexIndex=0,Size=5}}}};
        mark.AddPart(part,new RigidPlacement());
        mark.Parameters.Add(new MarkParameter{Name="H",Value=1100});mark.Parameters.Add(new MarkParameter{Name="Alpha",Value=30});
        using(var editor=new PolygonFormulaDialog(mark,part.Id))
        {
            editor.Show();Application.DoEvents();
            var grid=(DataGridView)editor.Controls.Find("ContourVertices",true).Single();
            Check(grid.Rows.Count==4&&!grid.AllowUserToAddRows&&!grid.AllowUserToDeleteRows,"seeds the existing topology without changing edge numbering");
            Check(editor.ValidateDraft().Outer[3].ExprX=="550","new binding starts from local numeric coordinates");
            editor.Close();Check(editor.Binding==null&&mark.PolygonBindings.Count==0,"closing the editor discards an uncommitted new binding");
        }
        var existing=new PolygonBinding{PartId=part.Id,Outer=part.PolygonPlate.Outer.Select(p=>new VertexExpr{ExprX=p.X.ToString(System.Globalization.CultureInfo.InvariantCulture),ExprY=p.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)}).ToList(),
            RoundHoles=new List<RoundHoleExpr>{new RoundHoleExpr{ExprCenterX="1000",ExprCenterY="100",ExprRadius="10"}}};
        mark.PolygonBindings.Add(existing);string before=Json.Write(mark);
        using(var editor=new PolygonFormulaDialog(mark,part.Id))
        {
            editor.Show();Application.DoEvents();
            var grid=(DataGridView)editor.Controls.Find("ContourVertices",true).Single();
            grid.Rows[3].Cells[1].Value="H*sin(Alpha)";grid.Rows[3].Cells[2].Value="H*cos(Alpha)";
            var candidate=editor.ValidateDraft();
            Check(candidate.Id==existing.Id&&candidate.RoundHoles.Single().ExprRadius=="10","editing preserves binding identity and existing hole formulas");
            Check(Math.Abs(double.Parse(Convert.ToString(grid.Rows[3].Cells[3].Value),System.Globalization.CultureInfo.InvariantCulture)-550)<1e-6,"preview evaluates formulas in degrees");
            Check(before==Json.Write(mark),"preview leaves the owner model and corner treatments unchanged");
            grid.Rows[3].Cells[1].Value="Unknown";bool rejected=false;
            try{editor.ValidateDraft();}catch(InvalidDataException){rejected=true;}
            Check(rejected&&before==Json.Write(mark),"invalid formula rejects without committing");
            grid.Rows[3].Cells[1].Value="H*sin(Alpha)";
            ((Button)editor.Controls.Find("AcceptContour",true).Single()).PerformClick();
            Check(editor.DialogResult==DialogResult.OK&&editor.Binding.Outer[3].ExprY=="H*cos(Alpha)","save returns the validated expressions");
        }
    }
}
