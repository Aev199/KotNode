using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using KotNode.AutoCAD;
using KotNode.Core;

static class RebarPathSmoke
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS rebar editor: "+message);}
    public static void Run()
    {
        var mark=new AssemblyMark();
        var part=new PartDefinition{Name="Анкер",Position="24",Material="А500С",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-100,0,0),new Vector3(-966,0,-500)},BendRadii=new List<double>{90}}};
        mark.AddPart(part,new RigidPlacement());mark.Parameters.Add(new MarkParameter{Name="d",Value=20});
        string before=Json.Write(mark);
        using(var editor=new RebarPathDialog(mark,part.Id))
        {
            editor.Show();Application.DoEvents();
            var points=(DataGridView)editor.Controls.Find("RebarPoints",true).Single();
            var bends=(DataGridView)editor.Controls.Find("RebarMandrels",true).Single();
            Check(points.Rows.Count==3&&bends.Rows.Count==1,"seeds axis points and tooling diameters");
            Check(editor.ValidateDraft().MandrelDiameters[0]=="160"&&Convert.ToString(bends.Rows[0].Cells[3].Value)=="90","converts axis R90 to tooling D160 and back");
            bends.Rows[0].Cells[1].Value="4*d";bool rejected=false;
            try{editor.ValidateDraft();}catch(InvalidDataException){rejected=true;}
            Check(rejected&&before==Json.Write(mark),"undersized periodic-profile tooling leaves owner unchanged");
            var profile=(ComboBox)editor.Controls.Find("BendProfile",true).Single();profile.SelectedIndex=0;
            var candidate=editor.ValidateDraft();
            Check(candidate.Profile==RebarBendProfile.Smooth&&Convert.ToString(bends.Rows[0].Cells[3].Value)=="50","profile selection updates permitted minimum and radius preview");
            points.Rows[2].Cells[3].Value="-1000*sin(30)";
            ((Button)editor.Controls.Find("AcceptRebarPath",true).Single()).PerformClick();
            Check(editor.DialogResult==DialogResult.OK&&editor.Binding.Points[2].Z=="-1000*sin(30)","save returns validated axis expressions");
            Check(before==Json.Write(mark),"editing does not commit into the owner model");
        }
        using(var editor=new RebarPathDialog(mark,part.Id))
        {editor.Show();Application.DoEvents();editor.Close();Check(editor.Binding==null&&before==Json.Write(mark),"cancel discards new axis formulas");}
    }
}
