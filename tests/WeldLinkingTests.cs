using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KotNode.Core;
static class WeldLinkingTests
{
    static int count;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);count++;Console.WriteLine("PASS linked weld: "+name);}
    static double Area(WeldCutPatch p)=>Math.Abs(p.Points.Select((x,i)=>x.X*p.Points[(i+1)%p.Points.Count].Y-x.Y*p.Points[(i+1)%p.Points.Count].X).Sum())/2;
    internal static void Run()
    {
        var mark=new AssemblyMark();
        mark.AddPart(new PartDefinition{Name="Лист",Position="1",Kind=PartKind.RectangularPlate,Plate=new RectangularPlateShape{Length=100,Width=80,Thickness=10}},new RigidPlacement());
        var frame=new RigidPlacement{Origin=new Vector3(0,0,5)};
        var raw=ParametricProjection.BuildStable(mark,frame,true,true).Curves;
        var edge=raw.First(c=>c.Cut&&!c.Circular&&Math.Abs(c.X1-c.X0)>50);
        var anchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=edge.InstanceId,SourceKey=edge.SourceKey,Param=(edge.SourceFrom+edge.SourceTo)/2};
        var source=new ViewWeldOverlay{InstanceId=edge.InstanceId,SourceKey=edge.SourceKey,LegMm=6};
        WeldCatalog.Register(mark,source);
        Check(mark.Schema==2&&mark.WeldDefinitions.Count==1,"shared definitions promote the mark schema to protect against old readers");
        var section=new ViewWeldOverlay{InstanceId=edge.InstanceId,SourceKey=edge.SourceKey,SectionOnly=true,SectionAnchor=Json.Copy(anchor),Side=ViewWeldSide.Left,DefinitionId=source.DefinitionId};
        WeldCatalog.Register(mark,section);
        Check(mark.WeldDefinitions.Count==1&&source.Id!=section.Id,"view and section share one definition but keep separate presentation IDs");
        WeldCatalog.Set(mark,section.DefinitionId,12,ViewWeldStyle.Site);
        var effective=new[]{WeldCatalog.Effective(mark,source),WeldCatalog.Effective(mark,section)};
        Check(effective.All(w=>w.LegMm==12),"editing through section changes the same leg on the source view");
        var patches=WeldSections.BuildLocal(raw,new[]{effective[1]},out var missing);
        Check(missing==0&&patches.Count==1&&Math.Abs(Area(patches[0])-72)<1e-7,"section-only weld creates a 12 mm fillet triangle without a view row");
        Check(ViewWelds.Build(raw,new[]{effective[1]},20,out missing).Count==0&&missing==0,"section-only weld never invents a visible row on another view");
        var leader=new ViewLeader{Kind=ViewLeaderKind.Weld,Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=section.Id},LandingOffsetX=80,LandingOffsetY=50};
        var leaders=ViewAnnotations.ResolveLeaders(new[]{leader},mark,raw,effective,20,out missing,patches);
        Check(missing==0&&leaders.Count==1&&leaders[0].Text=="12","leader can attach directly to section triangle and read shared leg");
        var center=new Point2(patches[0].Points.Average(p=>p.X),patches[0].Points.Average(p=>p.Y));
        Check(WeldSections.Distance(patches[0],center.X,center.Y)==0,"triangle interior is pickable for leader and edit commands");
        Check(WeldSections.Distance(patches[0],center.X+1000,center.Y+1000)>100,"triangle picking rejects distant points");
        WeldCatalog.Set(mark,source.DefinitionId,8,ViewWeldStyle.Factory);
        effective=new[]{WeldCatalog.Effective(mark,source),WeldCatalog.Effective(mark,section)};
        patches=WeldSections.BuildLocal(raw,new[]{effective[1]},out missing);
        leaders=ViewAnnotations.ResolveLeaders(new[]{leader},mark,raw,effective,20,out missing,patches);
        Check(leaders[0].Text=="8"&&Math.Abs(Area(patches[0])-32)<1e-7,"editing source view updates triangle and existing section leader together");
        var independent=Json.Copy(section);independent.Id=Guid.NewGuid();independent.DefinitionId=Guid.Empty;independent.LegMm=5;
        WeldCatalog.Register(mark,independent);
        Check(WeldCatalog.Effective(mark,independent).LegMm==5&&mark.WeldDefinitions.Count==2,"independent section weld has its own leg definition");
        mark.Parts[0].Plate.Length=200;
        var resized=ParametricProjection.BuildStable(mark,frame,true,true).Curves;
        var moved=WeldSections.BuildLocal(resized,new[]{WeldCatalog.Effective(mark,section)},out missing);
        Check(missing==0&&Math.Abs(moved[0].Points[0].X-patches[0].Points[0].X-50)<1e-7,"section weld follows its semantic edge point after plate resize");
        var loadedMark=Json.Copy(mark);var loadedSection=Json.Copy(section);
        Check(WeldCatalog.Effective(loadedMark,loadedSection).LegMm==8&&loadedSection.SectionAnchor.SourceKey==anchor.SourceKey,"DWG/family JSON roundtrip retains definition and section anchor");
        var family=new NodeFamilyTemplate{Name="Тест швов",Mark=mark};
        var inserted=NodeFamilyLibrary.Instantiate(family,"W-02","Копия");
        WeldCatalog.Set(inserted.Mark,section.DefinitionId,10,ViewWeldStyle.Site);
        Check(WeldCatalog.Effective(mark,section).LegMm==8&&WeldCatalog.Effective(inserted.Mark,section).LegMm==10,"new family mark owns independent definitions despite preserved internal IDs");
        var oldSchema=Json.Copy(mark);oldSchema.Schema=1;bool rejected=false;
        try{oldSchema.Validate();}catch(InvalidDataException){rejected=true;}
        Check(rejected,"shared definitions cannot be saved under old mark schema");
        rejected=false;try{WeldCatalog.Set(mark,section.DefinitionId,-2,ViewWeldStyle.Site);}catch(InvalidDataException){rejected=true;}
        Check(rejected&&WeldCatalog.Effective(mark,section).LegMm==8,"invalid leg edits preserve current definition");
        Check(ViewAnnotations.ResolveLeaders(new[]{leader},mark,resized,new[]{WeldCatalog.Effective(mark,section)},20,out missing,moved).Count==1&&missing==0,"section leader survives removal of original view presentation");
        var arc=new ParametricProjection.Curve2{InstanceId=anchor.InstanceId,SourceKey=anchor.SourceKey,
            Circular=true,X0=0,Y0=0,Radius=20,Start=Math.PI/2,Sweep=-Math.PI/2,SourceFrom=0,SourceTo=1};
        var arcAnchor=Json.Copy(anchor);arcAnchor.Param=.5;
        Check(WeldSections.TryLocalFrame(arcAnchor,new[]{arc},out var arcRoot,out var tangent)&&tangent.X>0&&tangent.Y<0,
            "clockwise curved contact keeps the correct semantic tangent direction");
        arc.SourceFrom=1;arc.SourceTo=0;
        Check(WeldSections.TryLocalFrame(arcAnchor,new[]{arc},out arcRoot,out tangent)&&tangent.X<0&&tangent.Y>0,
            "reversed source interval reverses the local tangent consistently");
        // Two finite straight contact edges: unequal orientations, stable IDs.
        var aId=Guid.NewGuid();var bId=Guid.NewGuid();
        var ea=new ParametricProjection.Curve2{InstanceId=aId,SourceKey="corner-a",X0=0,Y0=0,X1=-100,Y1=0,SourceFrom=0,SourceTo=1};
        var eb=new ParametricProjection.Curve2{InstanceId=bId,SourceKey="corner-b",X0=0,Y0=0,X1=60,Y1=80,SourceFrom=0,SourceTo=1};
        var ca=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=aId,SourceKey=ea.SourceKey,Param=.2};
        var cb=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bId,SourceKey=eb.SourceKey,Param=.2};
        var angled=new ViewWeldOverlay{InstanceId=aId,SourceKey=ea.SourceKey,SectionOnly=true,SectionAnchor=ca,SecondSectionAnchor=cb,LegMm=10};
        WeldCatalog.Register(mark,angled);
        Check(mark.Schema==15,"two-edge weld protects DWG against legacy reader");
        var corners=WeldSections.BuildLocal(new[]{ea,eb},new[]{angled},out missing);
        Check(missing==0&&corners.Count==1&&Math.Abs(Area(corners[0])-40)<1e-8&&
            corners[0].Points.Any(p=>Math.Abs(p.X-6)<1e-8&&Math.Abs(p.Y-8)<1e-8),"oblique weld follows both selected edges with true leg lengths");
        eb.X1=0;eb.Y1=100;
        corners=WeldSections.BuildLocal(new[]{ea,eb},new[]{Json.Copy(angled)},out missing);
        Check(missing==0&&Math.Abs(Area(corners[0])-50)<1e-8,"angle change recomputes the second leg after JSON roundtrip");
        eb.X0=5;eb.X1=5;eb.Y0=5;
        Check(WeldSections.BuildLocal(new[]{ea,eb},new[]{angled},out missing).Count==0&&missing==1,"lost contact suppresses weld rather than inventing geometry");
        Check(WeldSections.BuildLocal(new[]{ea},new[]{angled},out missing).Count==0&&missing==1,"removed second edge invalidates weld");
        // Untrimmed inclined plate: its visible side ends above the embedded plate.
        // Both directions and both true toes are preserved, without modifying the parts.
        eb.X0=3;eb.Y0=4;eb.X1=60;eb.Y1=80;
        Check(WeldSections.BuildLocal(new[]{ea,eb},new[]{angled},out missing).Count==0&&missing==1,
            "strict corner rejects intersection of extensions");
        var extended=Json.Copy(angled);extended.Id=Guid.NewGuid();extended.DefinitionId=Guid.Empty;extended.AllowCornerExtension=true;
        WeldCatalog.Register(mark,extended);
        Check(mark.Schema==16,"extended corner requires schema 16");
        corners=WeldSections.BuildLocal(new[]{ea,eb},new[]{Json.Copy(extended)},out missing);
        Check(missing==0&&corners.Count==1&&Math.Abs(Area(corners[0])-40)<1e-8&&
            corners[0].Points.Any(p=>Math.Abs(p.X-6)<1e-8&&Math.Abs(p.Y-8)<1e-8),
            "extended corner bridges an untrimmed oblique edge with both legs measured from the virtual root");
        eb.X0=6;eb.Y0=8;
        Check(WeldSections.BuildLocal(new[]{ea,eb},new[]{extended},out missing).Count==0&&missing==1,
            "toe at first contact alone is insufficient");
        eb.X0=12;eb.Y0=16;
        Check(WeldSections.BuildLocal(new[]{ea,eb},new[]{extended},out missing).Count==0&&missing==1,
            "extension longer than the leg is rejected");
        eb.X0=3;eb.Y0=4;eb.X1=3;eb.Y1=100;
        corners=WeldSections.BuildLocal(new[]{ea,eb},new[]{extended},out missing);
        // The first edge ends at x=0 so its virtual root at x=3 is also extended.
        Check(missing==0&&corners.Count==1&&Math.Abs(Area(corners[0])-50)<1e-8&&
            Math.Abs(corners[0].Points[0].X-3)<1e-8,
            "two short extensions update after a geometry change");
        extended.SecondSectionAlongSign=-1;
        Check(WeldSections.BuildLocal(new[]{ea,eb},new[]{extended},out missing).Count==0&&missing==1,
            "wrong ray is rejected");
        // Untrimmed tee: base x=-100..100, face starts at (3,4), heel at (10,0).
        ea.X0=0;ea.X1=-100;ea.Y0=ea.Y1=0;
        ea.X0=100;
        eb.X0=3;eb.Y0=4;eb.X1=60;eb.Y1=80;
        var endEdge=new ParametricProjection.Curve2{InstanceId=bId,SourceKey="end",X0=3,Y0=4,X1=10,Y1=0,SourceFrom=0,SourceTo=1};
        var tee=Json.Copy(angled);tee.Id=Guid.NewGuid();tee.DefinitionId=Guid.Empty;
        tee.AllowCornerExtension=true;tee.EndSectionAnchor=new ViewAnchor{Kind=ViewAnchorKind.EdgePoint,InstanceId=bId,SourceKey="end",Param=.5};
        tee.TeeWidthMm=12;tee.TeeProjectionMm=4;
        WeldCatalog.Register(mark,tee);
        Check(mark.Schema==17,"tee profile schema protects saved drawings");
        var teeRaw=new[]{ea,eb,endEdge};
        var teePatches=WeldSections.BuildLocal(teeRaw,new[]{Json.Copy(tee)},out missing);
        Check(missing==0&&teePatches.Count==1&&teePatches[0].Points.Count==4,"tee fills real untrimmed gap and outer profile");
        var pp=teePatches[0].Points;
        Check(Math.Abs(pp[0].X-3)<1e-8&&Math.Abs(pp[0].Y-4)<1e-8&&Math.Abs(pp[1].X-10)<1e-8&&
            Math.Abs(Math.Sqrt(Math.Pow(pp[2].X-pp[3].X,2)+Math.Pow(pp[2].Y-pp[3].Y,2))-12)<1e-8,
            "tee profile uses actual end and heel and independent weld width");
        var teeLeader=new ViewLeader{Kind=ViewLeaderKind.Weld,FullWeldLabel=true,WeldDesignation="Т1",WeldStandard="ГОСТ 11534-75",Target=new ViewAnchor{Kind=ViewAnchorKind.WeldMidpoint,WeldId=tee.Id}};
        Check(ViewAnnotations.FormatLeaderText(teeLeader,mark,new[]{tee})=="Т1\\PГОСТ 11534-75","tee designation never labels e as a leg");
        Check(WeldSections.Distance(teePatches[0],0,1)==0,"tee gap interior pickable");
        endEdge.Y1=2;
        Check(WeldSections.BuildLocal(teeRaw,new[]{tee},out missing).Count==0&&missing==1,"tee suppresses when end no longer contacts base");
        // Table 10 exact band boundaries and rejection of unsupported geometry.
        Check(GostT1.TryGet(2.5,2,100,1,out var td)&&td.EMax==4&&td.GNominal==3,"T1 thin plate, 100 degrees");
        Check(GostT1.TryGet(4.5,4,175,3,out td)&&td.EMax==7&&td.GNominal==3,"T1 thin plate merged angle cells");
        Check(GostT1.TryGet(6,5,100,0,out td)&&td.EMax==6,"T1 6 mm, 100 degrees");
        Check(GostT1.TryGet(9,8,110,0,out td)&&Math.Abs(td.EMax-8.6)<1e-8&&td.GNominal==3,"T1 0.4s+5");
        Check(GostT1.TryGet(12,10,120,0,out td)&&Math.Abs(td.EMax-12.2)<1e-8&&td.GNominal==4,"T1 0.6s+5");
        Check(GostT1.TryGet(12,10,135,0,out td)&&Math.Abs(td.EMax-15.8)<1e-8,"T1 0.9s+5");
        Check(GostT1.TryGet(30,21,175,3,out td)&&td.EMax==36&&td.GNominal==5,"T1 1.1s+3");
        Check(!GostT1.TryGet(12,8,120,0,out td)&&!GostT1.TryGet(12,10,90,0,out td)&&
            !GostT1.TryGet(31,25,120,0,out td)&&!GostT1.TryGet(2,2,120,1.01,out td),"T1 rejects invalid thickness, angle or gap");
        var tm=new AssemblyMark();
        var baseInst=tm.AddPart(new PartDefinition{Name="Закладная",Kind=PartKind.RectangularPlate,IncludeInSpec=false,Plate=new RectangularPlateShape{Length=200,Width=100,Thickness=12}},new RigidPlacement());
        var sideInst=tm.AddPart(new PartDefinition{Name="Лист",Kind=PartKind.RectangularPlate,IncludeInSpec=false,Plate=new RectangularPlateShape{Length=200,Width=100,Thickness=8}},new RigidPlacement());
        ea.InstanceId=baseInst.Id;eb.InstanceId=sideInst.Id;endEdge.InstanceId=sideInst.Id;
        ea.X0=100;ea.X1=-100;ea.Y0=ea.Y1=0;
        eb.X0=3.6;eb.Y0=4.8;eb.X1=60;eb.Y1=80;
        endEdge.X0=3.6;endEdge.Y0=4.8;endEdge.X1=10;endEdge.Y1=0;
        var at=Json.Copy(tee);at.Id=Guid.NewGuid();at.DefinitionId=Guid.Empty;at.TeeAutomaticT1=true;
        at.InstanceId=baseInst.Id;at.SectionAnchor.InstanceId=baseInst.Id;at.SecondSectionAnchor.InstanceId=sideInst.Id;at.EndSectionAnchor.InstanceId=sideInst.Id;
        at.TeeWidthMm=at.TeeProjectionMm=0;
        WeldCatalog.Register(tm,at);
        Check(tm.Schema==18&&WeldSections.TryConstructiveT1(at,teeRaw,tm,out td,out var autoPatch)&&
            Math.Abs(td.EMax-12.2)<1e-8&&td.GNominal==3&&Math.Abs(autoPatch.Points.Last().Y-td.EMax)<1e-8,
            "T1 automatic physical thickness and angle; e normal to base");
        Check(WeldSections.BuildLocal(teeRaw,new[]{Json.Copy(at)},out missing,tm).Count==1&&missing==0,"T1 rebuild after roundtrip");
        eb.Y0+=1;eb.Y1+=1;endEdge.Y0+=1;endEdge.Y1+=1;
        Check(WeldSections.TryConstructiveT1(at,teeRaw,tm,out td,out autoPatch)&&Math.Abs(td.Gap-1)<1e-8&&autoPatch.Points.Count==5,
            "T1 supports permissible root gap");
        eb.Y0+=3;eb.Y1+=3;endEdge.Y0+=3;endEdge.Y1+=3;
        Check(WeldSections.BuildLocal(teeRaw,new[]{at},out missing,tm).Count==0&&missing==1,"T1 rejects excessive root gap");
        Console.WriteLine(count+" linked weld checks passed");
    }
}
