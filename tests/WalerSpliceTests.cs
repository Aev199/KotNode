using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;

static class WalerSpliceTests
{
    static void Check(bool value,string text)
    {
        if(!value)throw new Exception(text);
        Console.WriteLine("PASS waler splice: "+text);
    }
    static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
    static PartInstance Instance(AssemblyMark mark,Guid id)=>mark.Instances.Single(i=>i.Id==id);
    static PartDefinition Part(AssemblyMark mark,Guid id)=>mark.Parts.Single(p=>p.Id==Instance(mark,id).PartId);
    static RigidPlacement Local(AssemblyMark mark,Guid id)=>Instance(mark,id).Placement.RelativeTo(mark.WalerSplice.Frame);

    public static void Run()
    {
        var families=NodeFamilyLibrary.BuiltIn().Where(f=>f.Mark.WalerSplice!=null).ToList();
        Check(families.Select(f=>f.Mark.WalerSplice.Rows.Count).SequenceEqual(new[]{2,3}),
            "both package sizes are available in the family picker");
        foreach(var family in families)
        {
            var inserted=NodeFamilyLibrary.Instantiate(family,"A","Пояс",new Dictionary<string,double>{
                {"Joint_1",-350},{"Gap_1",24},{"Row_gap",10},{"Cover_length_1",660}});
            var mark=inserted.Mark;
            var first=mark.WalerSplice.Rows[0];
            var second=mark.WalerSplice.Rows[1];
            double width=Part(mark,first.StartBeam).IBeam.Width;
            Check(mark.Schema==41&&mark.Instances.Count==mark.WalerSplice.Rows.Count*4&&
                Near(Local(mark,first.StartBeam).Origin.Z,-1200)&&
                Near(Local(mark,first.StartBeam).Origin.Z+Part(mark,first.StartBeam).IBeam.Length,-362)&&
                Near(Local(mark,first.EndBeam).Origin.Z,-338)&&
                Near(Local(mark,first.EndBeam).Origin.Z+Part(mark,first.EndBeam).IBeam.Length,1200)&&
                Near(Local(mark,second.EndBeam).Origin.Z,505),
                "each row has independent joint station and clearance between common outer ends");
            var lower=Local(mark,first.LowerPlate).Origin;
            var up=Local(mark,first.UpperPlate).Origin;
            var plate=Part(mark,first.UpperPlate).Plate;
            Check(Near(lower.Z,-680)&&Near(up.Z+plate.Width/2,-350)&&Near(plate.Length,width-16)&&
                Near(up.Y-plate.Thickness,Part(mark,first.StartBeam).IBeam.Height/2)&&
                Near(lower.Y,-Part(mark,first.StartBeam).IBeam.Height/2),
                "flange covers center on their own joint and touch both outer flange faces");
            Check(Near(Local(mark,second.StartBeam).Origin.X-Local(mark,first.StartBeam).Origin.X,width+10),
                "row clearance is measured between actual flange widths");

            Guid[] ids=mark.Instances.Select(i=>i.Id).ToArray();
            var mate=Part(mark,first.EndBeam);
            var replacement=Json.Copy(mate);
            string target=mate.IBeam.Profile=="50Б1"?"55Б1":"50Б1";
            replacement.IBeam=BeamCatalog.Create(target,mate.IBeam.Length);
            mark.ReplaceDefinition(mate.Id,replacement);
            ParametricEngine.Solve(mark);
            var edited=Part(mark,first.StartBeam).IBeam;
            var other=Part(mark,first.EndBeam).IBeam;
            Check(edited.Profile==target&&other.Profile==target&&Part(mark,second.StartBeam).IBeam.Profile!=target&&
                Near(Part(mark,first.UpperPlate).Plate.Length,edited.Width-16)&&
                Near(Local(mark,first.UpperPlate).Origin.Y,edited.Height/2+20)&&
                ids.SequenceEqual(mark.Instances.Select(i=>i.Id)),
                "editing the ending beam changes both halves of its row and updates covers without changing identities");
            var specification=mark.Specification();
            var firstCover=Part(mark,first.UpperPlate);
            double flangeCoverMass=(edited.Width-16)*660*20*7850/1e9;
            Check(specification.Count==mark.WalerSplice.Rows.Count&&specification.All(r=>r.Count==2)&&
                Near(specification.Single(r=>r.PartId==firstCover.Id).UnitMassKg,flangeCoverMass),
                "takeoff counts the two covers per row at their revised width");

            var section=inserted.Views.Single(v=>v.IsSection);
            var relative=section.RelativeFrame.InParent(Instance(mark,section.FrameAnchorId.Value).Placement);
            var geometry=ParametricProjection.BuildStable(mark,relative,true,false);
            Check(geometry.Sections.Any(s=>s.InstanceId==first.UpperPlate)&&geometry.Sections.Any(s=>s.InstanceId==first.StartBeam),
                "anchored transverse section still cuts the moved cover and its beam");
            NodePlacement.PlaceFamily(inserted,new Vector3(10000,5000,0));
            var reopened=Json.Read<NodeFamilyTemplate>(Json.Write(inserted));
            ParametricEngine.Solve(reopened.Mark);
            Check(reopened.Mark.Instances.Zip(inserted.Mark.Instances,(a,b)=>
                a.Id==b.Id&&Near(a.Placement.Origin.X,b.Placement.Origin.X)&&Near(a.Placement.Origin.Y,b.Placement.Origin.Y)).All(x=>x),
                "saved package rebuilds at its insertion point");
            var invalid=Json.Copy(mark);
            invalid.Parameters.Single(p=>p.Name=="Gap_1").Value=1000;
            var before=Json.Write(invalid);
            bool rejected=false;
            try{ParametricEngine.Solve(invalid);}catch(InvalidDataException){rejected=true;}
            Check(rejected&&Json.Write(invalid)==before,"invalid overlap rejects the rebuild without partial edits");
            int count=mark.Instances.Count;
            rejected=false;
            try{mark.CopyInstances(first.StartBeam,new[]{new Vector3(0,1000,0)});}catch(InvalidDataException){rejected=true;}
            Check(rejected&&mark.Instances.Count==count,"copy cannot inadvertently share a driven beam length");
            mark.RemoveInstance(first.UpperPlate);
            Check(mark.WalerSplice==null,"erasing a member releases the group without dangling references");
        }
    }
}
