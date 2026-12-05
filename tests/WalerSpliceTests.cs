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

    static void CheckCorner(AssemblyMark mark,double angle,double firstSetback,double secondSetback)
    {
        double half=angle*Math.PI/360;
        var normal=new Vector3(Math.Sin(half),-Math.Cos(half),0);
        var origin=mark.LayoutOrigin??new Vector3();
        foreach(var branch in new[]{mark.WalerCorner.First,mark.WalerCorner.Second})
        {
            double signedSetback=branch==mark.WalerCorner.First?firstSetback:-secondSetback;
            foreach(var id in branch.Beams)
            {
                var part=Part(mark,id);
                var placement=Instance(mark,id).Placement;
                foreach(double x in new[]{-part.IBeam.Width/2,part.IBeam.Width/2})
                {
                    var point=placement.ToWorld(new Vector3(x,part.IBeam.Height/2,MemberEndCuts.Z(part,true,x,part.IBeam.Height/2)));
                    var local=new Vector3(point.X-origin.X,point.Y-origin.Y,point.Z-origin.Z);
                    Check(Near(normal.Dot(local),signedSetback),"corner end lies on its branch's offset plane across the flange");
                }
            }
        }
    }

    static void Corners()
    {
        var families=NodeFamilyLibrary.BuiltIn().Where(f=>f.Mark.WalerCorner!=null&&f.Mark.WalerCorner.Covers==null&&!f.CornerReference.HasValue).ToList();
        Check(families.Select(f=>f.Mark.WalerCorner.First.Beams.Count).SequenceEqual(new[]{2,3}),"both corner package sizes are offered");
        var variant=NodeFamilyLibrary.Instantiate(families.Last(),"C","Угловой стык",new Dictionary<string,double>{
            {"Angle",63},{"Setback_A",12},{"Setback_B",27},{"Row_gap_A",16},{"L_B",1950}});
        var mark=variant.Mark;
        CheckCorner(mark,63,12,27);
        var a=mark.WalerCorner.First.Beams;
        var b=mark.WalerCorner.Second.Beams;
        var first=Part(mark,a[0]);
        var replacement=Json.Copy(first);
        replacement.EndCuts.Start=null;
        replacement.IBeam=BeamCatalog.Create("50Б1",first.IBeam.Length);
        mark.ReplaceDefinition(first.Id,replacement);
        var ids=mark.Instances.Select(i=>i.Id).ToArray();
        ParametricEngine.Solve(mark);
        CheckCorner(mark,63,12,27);
        var p0=Instance(mark,a[0]).Placement;
        var p1=Instance(mark,a[1]).Placement;
        Check(Near(p1.Origin.Y-p0.Origin.Y,(Part(mark,a[0]).IBeam.Width+Part(mark,a[1]).IBeam.Width)/2+16)&&
            Part(mark,a[0]).IBeam.Profile=="50Б1"&&Part(mark,b[0]).IBeam.Profile=="55Б1"&&
            ids.SequenceEqual(mark.Instances.Select(i=>i.Id)),"corner relayout follows actual profile widths and preserves beam identities");
        Check(!mark.Specification().Any(),"auxiliary corner beams are omitted from the default takeoff");
        Check(ParametricProjection.BuildStable(mark,variant.Views[0].Frame).Curves.Select(c=>c.InstanceId).Distinct().Count()==6,
            "parametric plan contains the two trimmed three-beam branches");
        NodePlacement.PlaceFamily(variant,new Vector3(7800,-3300,0));
        var reopened=Json.Copy(variant).Mark;
        ParametricEngine.Solve(reopened);
        CheckCorner(reopened,63,12,27);
        reopened.Parameters.Single(p=>p.Name=="Angle").Value=180;
        ParametricEngine.Solve(reopened);
        CheckCorner(reopened,180,12,27);
        reopened.Parameters.Single(p=>p.Name=="L_B").Value=1;
        var before=Json.Write(reopened);
        bool rejected=false;
        try{ParametricEngine.Solve(reopened);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&Json.Write(reopened)==before,"corner with no retained stock rejects the edits atomically");
    }

    static void MountingCovers()
    {
        var families=NodeFamilyLibrary.BuiltIn().Where(f=>f.Mark.WalerCorner?.Covers!=null).ToList();
        Check(families.Select(f=>f.Mark.WalerCorner.Covers.Plates.Count).SequenceEqual(new[]{2,3}),
            "mounting-cover families provide two and three vertically stacked rows");
        foreach(var family in families)
        {
            var variant=NodeFamilyLibrary.Instantiate(Json.Copy(family),"COVER",null,new Dictionary<string,double>{
                {"Angle",116},{"Setback_A",12},{"Setback_B",25},{"Cover_A",70},{"Cover_B",105},{"Cover_t",16}});
            var mark=variant.Mark;
            var corner=mark.WalerCorner;
            double previousZ=double.NegativeInfinity;
            foreach(var plateId in corner.Covers.Plates)
            {
                int row=corner.Covers.Plates.IndexOf(plateId);
                var a=Instance(mark,corner.First.Beams[row]).Placement;
                var b=Instance(mark,corner.Second.Beams[row]).Placement;
                var plate=Part(mark,plateId).Plate;
                var placement=Instance(mark,plateId).Placement;
                Check(Near(a.AxisX.Z,1)&&Near(b.AxisX.Z,1)&&Near(placement.Origin.Z,a.Origin.Z+Part(mark,corner.First.Beams[row]).IBeam.WebThickness/2)&&
                    Near(placement.Origin.Z,b.Origin.Z+Part(mark,corner.Second.Beams[row]).IBeam.WebThickness/2)&&placement.Origin.Z>previousZ,
                    "each cover sits on the top surface of both horizontal webs of its own row");
                var normal=new Vector3(Math.Sin(58*Math.PI/180),-Math.Cos(58*Math.PI/180),0);
                Check(Near(normal.Dot(placement.Origin),82)&&Near(normal.Dot(placement.ToWorld(new Vector3(0,plate.Width,0))),-130)&&
                    Near(plate.Width,212)&&Near(plate.Thickness,16),"cover crosses both setbacks and retains independent specified overlaps");
                previousZ=placement.Origin.Z;
            }
            var beam=Part(mark,corner.First.Beams[0]);
            var modified=Json.Copy(beam);
            modified.EndCuts.Start=null;
            string profile=beam.IBeam.Profile=="50Б1"?"55Б1":"50Б1";
            modified.IBeam=BeamCatalog.Create(profile,beam.IBeam.Length);
            var geometryBefore=Part(mark,corner.Covers.Plates[0]).Plate.Length;
            mark.ReplaceDefinition(beam.Id,modified);
            ParametricEngine.Solve(mark);
            Check(Part(mark,corner.Second.Beams[0]).IBeam.Profile==profile&&
                !Near(Part(mark,corner.Covers.Plates[0]).Plate.Length,geometryBefore),
                "editing either beam changes the paired profile and resizes its cover");
            Check(mark.Specification().Count==corner.Covers.Plates.Count&&
                Near(mark.Specification().Sum(r=>r.TotalMassKg),corner.Covers.Plates.Sum(id=>Part(mark,id).UnitMassKg())),
                "only mounting plates enter the takeoff at their solved dimensions");
            NodePlacement.PlaceFamily(variant,new Vector3(14300,5210,0));
            var stored=Json.Copy(variant).Mark;ParametricEngine.Solve(stored);
            Check(corner.Covers.Plates.All(id=>Near(Instance(mark,id).Placement.Origin.X,Instance(stored,id).Placement.Origin.X)),
                "cover identities and placement survive family serialization and relocation");
            var old=Json.Copy(stored);old.Schema=43;
            bool rejected=false;try{old.Validate();}catch(InvalidDataException){rejected=true;}
            Check(rejected,"older schema cannot silently discard covers");
            var removed=stored.WalerCorner.Covers.Plates[0];stored.RemoveInstance(removed);ParametricEngine.Solve(stored);
            Check(stored.WalerCorner.Covers.Plates[0]==Guid.Empty&&stored.Specification().Count==corner.Covers.Plates.Count-1,
                "removing one mounting plate preserves the other rows and corner geometry");
            stored.Parameters.Single(p=>p.Name=="Cover_A").Value=3000;
            var before=Json.Write(stored);rejected=false;
            try{ParametricEngine.Solve(stored);}catch(InvalidDataException){rejected=true;}
            Check(rejected&&Json.Write(stored)==before,"an oversized cover is rejected without partial changes");
        }
    }

    static void WebCovers()
    {
        var families=NodeFamilyLibrary.BuiltIn().Where(f=>f.Mark.WalerSplice?.Layout==WalerSpliceLayout.FlangesAndWeb||
            f.Mark.WalerSplice?.Layout==WalerSpliceLayout.AlignedWebAndFlange).ToList();
        Check(families.Select(f=>f.Mark.WalerSplice.Rows.Count).SequenceEqual(new[]{2,3,2,3}),
            "two and three rows are available for both new layouts");
        foreach(var family in families)
        {
            var variant=NodeFamilyLibrary.Instantiate(Json.Copy(family),"WEB",null,new Dictionary<string,double>{
                {"Joint_1",-350},{"Gap_1",24},{"Row_gap",10},{"Web_length_1",650},{"Web_t_1",14}});
            var mark=variant.Mark;
            var splice=mark.WalerSplice;
            var row=splice.Rows[0];
            var start=Part(mark,row.StartBeam).IBeam;
            var end=Part(mark,row.EndBeam).IBeam;
            var a=Local(mark,row.StartBeam).Origin;
            var b=Local(mark,row.EndBeam).Origin;
            var positive=Local(mark,row.PositiveWebPlate).Origin;
            var web=Part(mark,row.PositiveWebPlate).Plate;
            double lower=Math.Max(a.Y-start.Height/2+BeamSection.FlangeAt(start,0)+start.RootRadius,
                b.Y-end.Height/2+BeamSection.FlangeAt(end,0)+end.RootRadius);
            double upper=Math.Min(a.Y+start.Height/2-BeamSection.FlangeAt(start,0)-start.RootRadius,
                b.Y+end.Height/2-BeamSection.FlangeAt(end,0)-end.RootRadius);
            Check(mark.Schema==45&&Near(positive.X,a.X+start.WebThickness/2)&&Near(positive.X,b.X+end.WebThickness/2)&&
                Near(positive.Y,lower+8)&&Near(positive.Y+web.Length,upper-8)&&
                Near(positive.Z,-675)&&Near(web.Width,650)&&Near(web.Thickness,14),
                "web cover makes contact with both webs inside the common root clearance and straddles its shifted joint");
            bool mixed=splice.Layout==WalerSpliceLayout.AlignedWebAndFlange;
            var flange=Local(mark,row.LowerPlate).Origin;
            Check(Near(flange.Y,a.Y-start.Height/2)&&Near(flange.Y,b.Y-end.Height/2)&&
                (mixed?row.UpperPlate==Guid.Empty&&row.NegativeWebPlate==Guid.Empty:
                    Near(Local(mark,row.NegativeWebPlate).Origin.X+web.Thickness,a.X-start.WebThickness/2)),
                "aligned flange stays in contact and the opposite web cover follows the selected layout");
            Check(mark.Specification().Sum(s=>s.Count)==splice.Rows.Count*(mixed?2:4),
                "takeoff counts all actual flange and web covers");
            var section=variant.Views.Single(v=>v.IsSection);
            var frame=section.RelativeFrame.InParent(Instance(mark,section.FrameAnchorId.Value).Placement);
            var projection=ParametricProjection.BuildStable(mark,frame,true,false);
            Check(projection.Sections.Any(s=>s.InstanceId==row.PositiveWebPlate)&&projection.Sections.Any(s=>s.InstanceId==row.StartBeam),
                "the anchored transverse section cuts the web cover and its host beam");
            if(mixed)
            {
                var replacement=Json.Copy(Part(mark,row.EndBeam));
                replacement.IBeam=BeamCatalog.Create("60Б1",end.Length);
                mark.ReplaceDefinition(replacement.Id,replacement);
                ParametricEngine.Solve(mark);
                Check(Part(mark,row.StartBeam).IBeam.Profile=="50Б1"&&Part(mark,row.EndBeam).IBeam.Profile=="60Б1",
                    "independent profile selection preserves the other half during transition updates");
            }
            NodePlacement.PlaceFamily(variant,new Vector3(10500,-6500,0));
            var stored=Json.Copy(variant).Mark;ParametricEngine.Solve(stored);
            Check(Near(Local(mark,row.PositiveWebPlate).Origin.Z,Local(stored,row.PositiveWebPlate).Origin.Z)&&
                mark.Specification().Sum(s=>s.TotalMassKg)==stored.Specification().Sum(s=>s.TotalMassKg),
                "stored families retain cover position and quantities after reinsertion");
            stored.Parameters.Single(p=>p.Name=="Web_inset_1").Value=500;
            var snapshot=Json.Write(stored);bool rejected=false;
            try{ParametricEngine.Solve(stored);}catch(InvalidDataException){rejected=true;}
            Check(rejected&&Json.Write(stored)==snapshot,"invalid web-cover clearance rolls back the entire solve");
        }
    }

    static void CenteredTransitions()
    {
        var template=NodeFamilyLibrary.CreateCenteredWalerTransition(
            new[]{"60Б1","10Б1","55Б1","20У"},new[]{"40К4","40К19","55Б1","30Ш1"});
        var first=NodeFamilyLibrary.Instantiate(template,"ПР-1",null,new Dictionary<string,double>{
            {"Gap_1",24},{"Joint_1",-350},{"Row_gap",13},{"Cover_length_1",660},{"Web_length_1",620}});
        var mark=first.Mark;
        var row=mark.WalerSplice.Rows[0];
        var a=Part(mark,row.StartBeam).IBeam;
        var b=Part(mark,row.EndBeam).IBeam;
        var beam=Local(mark,row.StartBeam).Origin;
        var end=Local(mark,row.EndBeam).Origin;
        var flange=Part(mark,row.UpperShim).Plate;
        var web=Part(mark,row.PositiveWebShim).Plate;
        var upper=Local(mark,row.UpperShim).Origin;
        var lower=Local(mark,row.LowerShim).Origin;
        var positive=Local(mark,row.PositiveWebShim).Origin;
        var negative=Local(mark,row.NegativeWebShim).Origin;
        Check(mark.Schema==53&&mark.WalerSplice.Rows.Count==4&&Near(beam.X,end.X)&&Near(beam.Y,end.Y)&&
            Near(Local(mark,mark.WalerSplice.Rows[1].StartBeam).Origin.X-beam.X,(b.Width+435)/2+13),
            "mixed package centers both halves and spaces rows by their larger flanges");
        Check(Near(upper.Y,a.Height/2)&&Near(upper.Y-flange.Thickness,b.Height/2)&&
            Near(lower.Y,-b.Height/2)&&Near(lower.Y-flange.Thickness,-a.Height/2)&&
            Near(upper.Z,-338)&&Near(flange.Width,318)&&Near(flange.Length,Part(mark,row.UpperPlate).Plate.Length),
            "flange shims touch the shorter profile and cover, stopping at the gap");
        Check(Near(positive.X,beam.X+a.WebThickness/2)&&Near(positive.X+web.Thickness,beam.X+b.WebThickness/2)&&
            Near(negative.X,beam.X-b.WebThickness/2)&&Near(negative.X+web.Thickness,beam.X-a.WebThickness/2)&&
            Near(positive.Z,-660)&&Near(web.Width,298)&&Near(web.Length,Part(mark,row.PositiveWebPlate).Plate.Length),
            "web shims can sit on the opposite half from the flange shims");
        var same=mark.WalerSplice.Rows[2];
        var inactive=new[]{same.UpperShim,same.LowerShim,same.PositiveWebShim,same.NegativeWebShim};
        var projection=ParametricProjection.BuildStable(mark,first.Views[0].Frame);
        Check(inactive.All(id=>new AnnotationLifecycle(mark).Instance(id)==AnnotationReferenceState.Dormant)&&
            projection.Curves.Any(c=>c.InstanceId==row.UpperShim)&&
            !projection.Curves.Any(c=>inactive.Contains(c.InstanceId)),
            "equal profiles keep dormant references without projecting placeholder plates");
        foreach(var section in first.Views.Where(v=>v.IsSection))
        {
            var cut=ParametricProjection.BuildStable(mark,section.Frame,true,false);
            var expectedShim=section.Name=="1-1"?row.PositiveWebShim:row.UpperShim;
            Check(cut.Sections.Any(s=>s.InstanceId==expectedShim),"each section cuts the shims on its own half");
        }
        NodePlacement.PlaceFamily(first,new Vector3(12000,-3100,0));
        first=Json.Copy(first);
        mark=first.Mark;
        ParametricEngine.Solve(mark);
        var second=NodeFamilyLibrary.Instantiate(first,"ПР-2",null).Mark;
        var sheet=new DrawingSheet{NodeIds=new List<Guid>{mark.Id,second.Id}};
        var drawing=new DrawingNodes{Schema=2,Nodes=new List<AssemblyMark>{mark,second},ActiveId=mark.Id,
            Sheets=new List<DrawingSheet>{sheet}};
        var shimKey=PartIdentity.Key(Part(mark,row.UpperShim));
        SheetSpecItem FlangeItem()=>SheetNumbering.Items(drawing,sheet).Single(i=>PartIdentity.Key(i.Part)==shimKey);
        var number=FlangeItem().Number;
        void CheckTableTotals(long expectedCount)
        {
            var items=SheetNumbering.Items(drawing,sheet);
            double expectedMass=drawing.Nodes.Sum(n=>n.Specification().Sum(s=>s.TotalMassKg));
            var drawings=SheetNumbering.Details(drawing,sheet);
            Check(items.Sum(i=>i.Count)==expectedCount&&drawings.DetailSketches.Count==items.Count&&
                Near(SheetNumbering.Specification(drawing,sheet).TotalMassKg,expectedMass)&&
                Near(drawings.TotalMassKg,expectedMass)&&Near(SheetNumbering.SteelConsumption(drawing,sheet).TotalMassKg,expectedMass),
                "common specification, detail sketches and steel schedule reconcile with live plate counts and mass across both nodes");
        }
        long originalCount=2*mark.Specification().Sum(s=>s.Count);
        Check(FlangeItem().Count==4&&FlangeItem().Nodes.Count==2,"identical shims share one position across both nodes");
        CheckTableTotals(originalCount);

        void EditEnd(string profile)
        {
            var replacement=Json.Copy(Part(mark,row.EndBeam));
            replacement.IBeam=BeamCatalog.Create(profile,replacement.IBeam.Length);
            mark.ReplaceDefinition(replacement.Id,replacement);
            ParametricEngine.Solve(mark);
        }
        var ids=mark.Instances.Select(i=>i.Id).ToArray();
        EditEnd("60Б1");
        Check(Part(mark,row.StartBeam).IBeam.Profile=="60Б1"&&FlangeItem().Number==number&&FlangeItem().Count==2,
            "changing one beam affects its own transition only and keeps the other node's position");
        CheckTableTotals(originalCount-4);
        EditEnd("40К4");
        Check(mark.Instances.Select(i=>i.Id).SequenceEqual(ids)&&FlangeItem().Number==number&&FlangeItem().Count==4&&
            new AnnotationLifecycle(mark).Instance(row.UpperShim)==AnnotationReferenceState.Active,
            "returning to the original pair restores shim geometry, position number and annotations");
        CheckTableTotals(originalCount);
        mark.Parameters.Single(p=>p.Name=="Web_t_1").Value=1000;
        var before=Json.Write(mark);
        bool rejected=false;
        try{ParametricEngine.Solve(mark);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&Json.Write(mark)==before,"invalid cover width envelope leaves the previous geometry intact");
    }

    public static void Run()
    {
        var families=NodeFamilyLibrary.BuiltIn().Where(f=>f.Mark.WalerSplice?.Layout==WalerSpliceLayout.Flanges).ToList();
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
        Corners();
        MountingCovers();
        WebCovers();
        CenteredTransitions();
    }
}
