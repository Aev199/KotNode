using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;

static class ReferenceWalerTests
{
    static void Check(bool pass,string message)
    {
        if(!pass)throw new Exception(message);
        Console.WriteLine("PASS reference waler: "+message);
    }

    static bool Near(double a,double b,double tolerance=1e-7)=>Math.Abs(a-b)<=tolerance;

    static void Corners()
    {
        foreach(var sample in new[]{(Number:18,Mass:27.00),(Number:19,Mass:31.22),(Number:20,Mass:14.44),(Number:21,Mass:13.66)})
        {
            var mark=NodeFamilyLibrary.CreateReferenceCorner(sample.Number).Mark;
            Check(Near(AssemblyReporting.BuildMarkSpec(mark).TotalMassKg,sample.Mass,.015),
                "reference corner takeoff uses the plate blanks from the schedules");
        }
        var template=NodeFamilyLibrary.CreateReferenceCorner(19,new[]{"40Ш2","55Б1","70Ш1","50Б1"},new[]{"55Б1","60Б1"});
        var variant=NodeFamilyLibrary.Instantiate(Json.Copy(template),"CORNER-MIX",null,
            new Dictionary<string,double>{{"Angle",107},{"Setback_A",10},{"Setback_B",15}}).Mark;
        var corner=variant.WalerCorner;
        double a=107*Math.PI/180;
        var normal=new Vector3(Math.Sin(a/2),-Math.Cos(a/2),0);
        foreach(var branch in new[]{corner.First,corner.Second})
        {
            foreach(Guid id in branch.Beams)
            {
                var inst=variant.Instances.Single(i=>i.Id==id);var part=variant.Parts.Single(p=>p.Id==inst.PartId);
                var end=inst.Placement.ToWorld(new Vector3(0,0,MemberEndCuts.Z(part,true,0,0)));
                Check(Near(end.Dot(normal),branch==corner.First?10:-15)&&Near(inst.Placement.AxisX.Z,1),
                    "mixed rows retain horizontal webs and meet the actual common corner plane");
            }
        }
        Check(corner.First.Beams.Count==4&&corner.Second.Beams.Count==2&&
            variant.Instances.Count(i=>variant.Parts.Any(p=>p.Id==i.PartId&&p.Name=="Угловой лист"))==4&&
            template.Mark.Parameters.Single(p=>p.Name=="Angle").Value==115,
            "unequal branch lists survive instantiation and leave the reference template independent");
    }

    static void WallAndSeats()
    {
        var nodes=new DrawingNodes();
        var sheet=new DrawingSheet{Name="Примыкания и столики"};
        nodes.Sheets.Add(sheet);
        foreach(int reference in new[]{22,23})
        {
            var template=NodeFamilyLibrary.CreateReferenceWall(reference);
            Check(Near(AssemblyReporting.BuildMarkSpec(template.Mark).TotalMassKg,reference==22?12.43:18.65,.015),
                "two wall plates account for the scheduled stock while contextual pieces stay outside takeoff");
            var copy=NodeFamilyLibrary.Instantiate(template,"W"+reference,null,
                new Dictionary<string,double>{{"Wall_D",630},{"Link_spacing",340},{"Link_t",12}}).Mark;
            var pipe=copy.Instances.Single(i=>copy.Parts.Any(p=>p.Id==i.PartId&&p.Kind==PartKind.Pipe));
            var plate=copy.Parts.Single(p=>p.Kind==PartKind.PolygonPlate).PolygonPlate;
            Check(copy.Instances.Where(i=>copy.Parts.Any(p=>p.Id==i.PartId&&p.Kind==PartKind.PolygonPlate)).All(i=>
            {
                var lower=i.Placement.ToWorld(new Vector3(plate.Outer[0].X,0,0));
                var upper=i.Placement.ToWorld(new Vector3(plate.Outer[0].X+plate.SideBevel.LeftShift,0,plate.Thickness));
                double Radius(Vector3 p)=>Math.Sqrt(Math.Pow(p.X-pipe.Placement.Origin.X,2)+Math.Pow(p.Y-pipe.Placement.Origin.Y,2));
                return Near(Radius(lower),315)&&Near(Radius(upper),315);
            }),"both machined faces follow the resized cylinder");
            nodes.Nodes.Add(template.Mark);sheet.NodeIds.Add(template.Mark.Id);
        }
        foreach(var item in new[]{(Code:"50Б1",Length:640,Mass:46.4),(Code:"55Б1",Length:690,Mass:61.41)})
        {
            var family=NodeFamilyLibrary.CreateReferenceSeat(item.Code);
            var part=family.Mark.Parts.Single();
            var profile=part.IBeam;
            Check(Near(MemberEndCuts.Z(part,false,0,0),item.Length-240)&&
                Near(MemberEndCuts.Z(part,false,0,profile.Height/2),item.Length)&&Near(part.UnitMassKg(),item.Mass,.01),
                "the upper-half seat uses the section dimensions and the full rolled-stock takeoff");
            var view=family.Views.Single(v=>v.Name=="Вид сбоку");
            var outline=ParametricProjection.BuildStable(family.Mark,view.Frame,false,true).Curves;
            Check(outline.All(c=>c.Y0>=-1e-7&&c.Y1>=-1e-7)&&
                outline.Any(c=>Near(c.X0,item.Length-240)&&Near(c.Y0,0)||Near(c.X1,item.Length-240)&&Near(c.Y1,0)),
                "the side view shows the tapered web and omits the removed lower flange");
            nodes.Nodes.Add(family.Mark);sheet.NodeIds.Add(family.Mark.Id);
        }
        var spec=SheetNumbering.Specification(nodes,sheet);
        Check(spec.Rows.Any(r=>r.Length==1&&r[0]=="Опорные столики")&&
            spec.Rows.Any(r=>r.Length==1&&r[0]=="Связи с ограждением")&&
            SheetNumbering.Items(nodes,sheet).Count==4,"the sheet lists one seat per mark in its own specification section");
    }

    public static void Run()
    {
        Corners();
        WallAndSeats();
    }
}
