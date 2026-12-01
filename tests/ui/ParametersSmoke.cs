using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using KotNode.Core;
using KotNode.AutoCAD;

static class ParametersSmoke
{
    static IEnumerable<Control> Children(Control c)=>c.Controls.Cast<Control>().SelectMany(x=>new[]{x}.Concat(Children(x)));
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS parameters UI: "+name);}
    static void Show(Form form,Action work)
    {
        Exception failure=null;
        form.Shown+=(s,e)=>form.BeginInvoke(new Action(()=>{try{work();}catch(Exception ex){failure=ex;}finally{form.Close();}}));
        form.ShowDialog();if(failure!=null)throw failure;
    }

    static void NewLinearArray()
    {
        var mark=new AssemblyMark();
        mark.Parameters.Add(new MarkParameter{Name="N_ribs",Value=3});
        mark.AddPart(new PartDefinition{Name="Поперечное ребро",Kind=PartKind.RectangularPlate,
            Plate=new RectangularPlateShape{Length=280,Width=800,Thickness=8}},new RigidPlacement());
        using(var dialog=new ParametersDialog(mark))Show(dialog,()=>{
            var grid=Children(dialog).OfType<DataGridView>().Single(g=>g.Columns.Contains("Kind"));
            var tab=(TabPage)grid.Parent;((TabControl)tab.Parent).SelectedTab=tab;
            Exception failure=null;
            dialog.BeginInvoke(new Action(()=>{
                Fields fields=null;
                try
                {
                    fields=Application.OpenForms.OfType<Fields>().Single();
                    fields.ValidationFailed=ex=>{failure=ex;fields.Close();};
                    var inputs=(Dictionary<string,Control>)typeof(Fields).GetField("inputs",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(fields);
                    var kind=(ComboBox)inputs["kind"];
                    Action<string> select=value=>kind.SelectedIndex=kind.Items.Cast<KeyValuePair<string,string>>().ToList().FindIndex(p=>p.Key==value);
                    Check(!inputs["cnt"].Enabled&&!inputs["ny"].Enabled,"new placement initially disables array counts");
                    select("LinearArray");
                    Check(inputs["cnt"].Enabled&&!inputs["ny"].Enabled&&!inputs["rx"].Enabled,"selecting linear array immediately enables count");
                    select("RectangularArray");
                    Check(inputs["cnt"].Enabled&&inputs["ny"].Enabled&&!inputs["z"].Enabled,"selecting grid enables both counts");
                    select("CircularArray");
                    Check(inputs["cnt"].Enabled&&!inputs["ny"].Enabled&&inputs["rz"].Enabled,"selecting circular array enables count and angle");
                    select("OffsetFromPart");
                    Check(!inputs["cnt"].Enabled&&!inputs["ny"].Enabled&&inputs["rx"].Enabled,"returning to placement restores field availability");
                    select("LinearArray");
                    inputs["y"].Text="300";inputs["cnt"].Text="N_ribs-1";
                    ((Button)fields.AcceptButton).PerformClick();
                }
                catch(Exception ex){failure=ex;fields?.Close();}
            }));
            Children(tab).OfType<Button>().Single(b=>b.Text=="+ Правило / массив").PerformClick();
            if(failure!=null)throw failure;
            Check(mark.PlacementRules.Count==1&&mark.PlacementRules[0].Kind==PlacementRuleKind.LinearArray
                &&mark.PlacementRules[0].ExprCount=="N_ribs-1","new linear array accepts formula quantity");
            ParametricEngine.Solve(mark);
            Check(mark.Instances.Count==2&&Math.Abs(mark.Instances[1].Placement.Origin.Y-300)<1e-8,
                "formula quantity creates second transverse rib at the requested step");
        });
    }

    internal static void Run()
    {
        NewLinearArray();
        var m=new AssemblyMark();
        m.Parameters.AddRange(new[]{new MarkParameter{Name="L_base",Value=1400,Group="Закладная"},new MarkParameter{Name="d_anchor",Label="Диаметр анкера",Value=20,Group="Анкеры"},new MarkParameter{Name="Bend_trim",Formula="d_anchor/2",Value=10,Group="Анкеры"}});
        using(var dialog=new ParametersDialog(m))Show(dialog,()=>{
            var all=Children(dialog).ToArray();var grid=all.OfType<DataGridView>().Single(g=>g.Columns.Contains("Name"));
            var group=all.OfType<ComboBox>().Single(c=>c.Items.Contains("Все группы"));
            var mode=all.OfType<ComboBox>().Single(c=>c.Items.Contains("Все параметры"));
            var search=all.OfType<TextBox>().Single();
            group.SelectedItem="Анкеры";
            var row=grid.Rows.Cast<DataGridViewRow>().Single(r=>Convert.ToString(r.Cells[0].Value)=="d_anchor");row.Cells[2].Value="25";
            group.SelectedItem="Закладная";
            Check(m.Parameters.Count==3&&m.Parameters[1].Value==25,"filter commits edited row and retains hidden parameters");
            group.SelectedItem="Все группы";mode.SelectedItem="Вычисляемые";
            Check(grid.Rows.Count==1&&Convert.ToString(grid.Rows[0].Cells[0].Value)=="Bend_trim","calculated filter shows only formula parameter");
            mode.SelectedIndex=0;search.Text="ДИАМЕТР";
            Check(grid.Rows.Count==1&&Convert.ToString(grid.Rows[0].Cells[0].Value)=="d_anchor","case independent search by description");
            all.OfType<Button>().Single(b=>b.Text=="Удалить"&&b.Parent.Parent==grid.Parent).PerformClick();
            Check(m.Parameters.Count==2&&!m.Parameters.Any(p=>p.Name=="d_anchor")&&m.Parameters.Any(p=>p.Name=="L_base"),"filtered deletion targets correct parameter");
        });
        m=new AssemblyMark();
        var anchor=m.AddPart(new PartDefinition{Name="Анкер",Kind=PartKind.Pipe,Pipe=new PipeShape{OuterDiameter=20,Thickness=2,Length=200}},new RigidPlacement());
        m.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=anchor.Id,ExprX="500",ExprY="230",ExprCount="3",ExprCountY="4"});
        ParametricEngine.Solve(m);var id=m.PlacementRules[0].Id;var child=m.PlacementRules[0].GeneratedInstanceIds[0];
        using(var dialog=new ParametersDialog(m))Show(dialog,()=>{
            var all=Children(dialog).ToArray();var grid=all.OfType<DataGridView>().Single(g=>g.Columns.Contains("Kind"));
            var tab=(TabPage)grid.Parent;((TabControl)tab.Parent).SelectedTab=tab;grid.CurrentCell=grid.Rows[0].Cells[0];
            Exception failure=null;
            dialog.BeginInvoke(new Action(()=>{
                Fields fields=null;
                try
                {
                    fields=Application.OpenForms.OfType<Fields>().Single();
                    fields.ValidationFailed=ex=>{failure=ex;fields.Close();};
                    var inputs=(Dictionary<string,Control>)typeof(Fields).GetField("inputs",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(fields);
                    Check(inputs["x"].Text=="500"&&inputs["ny"].Text=="4","editor loads saved values");
                    Check(fields.Get("kind")=="RectangularArray"&&fields.Get("target")==anchor.Id.ToString()
                        &&fields.Get("ref")==Guid.Empty.ToString(),"modal display retains saved rule kind, target and support");
                    inputs["x"].Text="600";inputs["cnt"].Text="2";inputs["ny"].Text="3";
                    ((Button)fields.AcceptButton).PerformClick();
                }
                catch(Exception ex){failure=ex;fields?.Close();}
            }));
            Children(tab).OfType<Button>().Single(b=>b.Text=="Изменить").PerformClick();
            if(failure!=null)throw failure;
            Check(m.PlacementRules.Count==1&&m.PlacementRules[0].Id==id&&m.PlacementRules[0].ExprX=="600","editing replaces rule and retains its ID");
            ParametricEngine.Solve(m);Check(m.Instances.Count==6&&m.Instances.Any(i=>i.Id==child),"edited grid resizes and retains surviving child");
        });
    }
}
