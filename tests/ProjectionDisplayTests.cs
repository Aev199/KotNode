using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class ProjectionDisplayTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS projection display: "+name);}
    static ParametricProjection.Curve2 Line(double x0,double y0,double x1,double y1,bool hidden=true)=>new ParametricProjection.Curve2
        {InstanceId=Guid.NewGuid(),SourceKey="edge",X0=x0,Y0=y0,X1=x1,Y1=y1,Hidden=hidden};
    static double Overlap(ParametricProjection.Curve2 a,ParametricProjection.Curve2 b)
    {
        double ax=a.X1-a.X0,ay=a.Y1-a.Y0,len=Math.Sqrt(ax*ax+ay*ay);if(len<1e-7)return 0;
        ax/=len;ay/=len;
        if(Math.Abs((b.X0-a.X0)*ay-(b.Y0-a.Y0)*ax)>1e-4||Math.Abs((b.X1-a.X0)*ay-(b.Y1-a.Y0)*ax)>1e-4)return 0;
        double u=(b.X0-a.X0)*ax+(b.Y0-a.Y0)*ay,v=(b.X1-a.X0)*ax+(b.Y1-a.Y0)*ay;
        return Math.Max(0,Math.Min(len,Math.Max(u,v))-Math.Max(0,Math.Min(u,v)));
    }
    static int Overlaps(List<ParametricProjection.Curve2> lines)
    {int count=0;for(int i=0;i<lines.Count;i++)for(int j=i+1;j<lines.Count;j++)if(Overlap(lines[i],lines[j])>1e-3)count++;return count;}
    internal static void Run()
    {
        var preference=new CompactSavePreference();int value=50;
        preference.Begin(()=>value,v=>value=v);preference.Begin(()=>value,v=>value=v);
        preference.End(()=>value,v=>value=v);
        Check(value==0,"nested managed saves keep full-save mode until the outer save finishes");
        preference.End(()=>value,v=>value=v);Check(value==50,"save completion restores the previous global preference");
        preference.Begin(()=>value,v=>value=v);value=25;preference.End(()=>value,v=>value=v);
        Check(value==25,"a preference changed by the user during saving is preserved");
        value=0;preference.Begin(()=>value,v=>value=v);preference.End(()=>value,v=>value=v);
        Check(value==0,"existing user ISAVEPERCENT=0 remains unchanged");
        Check(CompactSavePreference.IsSave("_.QSAVE")&&CompactSavePreference.IsSave("-SAVEAS")&&!CompactSavePreference.IsSave("PURGE"),"only explicit drawing save commands enter compact-save mode");
        var raw=new List<ParametricProjection.Curve2>{Line(0,0,600,0),Line(1000,0,200,0)};
        string saved=Json.Write(raw);
        var chains=ProjectionDisplay.Chains(raw,c=>"anchor");
        Check(chains.Count==1&&Math.Abs(chains[0].TotalLength-1000)<1e-6,"partially coincident hidden bars produce one uninterrupted dash path");
        Check(saved==Json.Write(raw),"display union preserves all semantic source curves and parameters");
        Check(ProjectionDisplay.Chains(raw,c=>c.InstanceId.ToString()).Count==2,"different appearances remain separate");
        raw=new List<ParametricProjection.Curve2>{Line(0,0,400,0),Line(500,0,1000,0)};
        Check(ProjectionDisplay.Chains(raw,c=>"anchor").Count==2,"a deliberately suppressed gap is not bridged");
        raw.Add(Line(1000,0,1000,20));raw.Add(Line(1000,20,0,20));raw.Add(Line(0,20,0,0));raw.Add(Line(400,0,500,0));
        chains=ProjectionDisplay.Chains(raw,c=>"anchor");
        Check(chains.Count==1&&chains[0].Closed&&Math.Abs(chains[0].TotalLength-2040)<1e-6,"connected hidden outline keeps one dash phase through corners and caps");
        raw=new List<ParametricProjection.Curve2>{Line(0,0,1000,0),Line(0,.01,1000,.01),Line(0,0,1000,0,false)};
        chains=ProjectionDisplay.Chains(raw,c=>"anchor");
        Check(chains.Count==3&&chains.Count(c=>!c.Hidden)==1,"close parallel contours and explicit visible edges are preserved");
        var m=new AssemblyMark{Schema=31};
        var seed=m.AddPart(new PartDefinition{Name="Anchor",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,BendRadii=new List<double>{90},Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-120,0,0),new Vector3(-986,0,-500)}}},new RigidPlacement());
        var array=new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=seed.Id,ExprX="300",ExprY="300",ExprCount="4",ExprCountY="4"};
        m.PlacementRules.Add(array);ParametricEngine.Solve(m);
        var frame=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        raw=ParametricProjection.BuildStable(m,frame,false,true).Curves;
        var selected=ViewLineOverrides.Chain(raw).Where(c=>c.InstanceId==seed.Id).ToList();var view=Guid.NewGuid();
        var rules=selected.SelectMany(ch=>ViewLineOverrides.CreateForChain(ch,ViewLineMode.Hidden,false,Guid.NewGuid()))
            .Select(line=>new AnnotationRule{OwnerViewId=view,SourceInstanceId=seed.Id,Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},Template=new AnnotationTemplate{Line=line}}).ToList();
        void Verify(string label)
        {
            var projection=ParametricProjection.BuildStable(m,frame,false,true);
            var expanded=AnnotationRules.Expand(m,view,rules,false).Lines;
            var edited=ViewLineOverrides.Apply(projection.Curves,expanded,true,out var missing,m,coincidentSources:projection.CoincidentSources);
            var displayed=ProjectionDisplay.Chains(edited,c=>"anchor");var segments=displayed.SelectMany(c=>c.Segments).ToList();
            Check(missing==0&&Overlaps(segments)==0,label+": no collinear hidden overprint");
            Check(displayed.Count<ViewLineOverrides.Chain(edited).Count,label+": contiguous dash paths are joined across depth rows");
            Check(edited.All(c=>new[]{c.At(0),c.At(.5),c.At(1)}.All(p=>segments.Any(s=>ViewLineOverrides.DistanceToCurve(s,p.X,p.Y,out _,out _,out _)<=.002))),
                label+": projected outline coverage is retained");
        }
        Verify("16 bent anchors");
        m.PlacementRules.Single().ExprCount="3";m.PlacementRules.Single().ExprCountY="2";ParametricEngine.Solve(m);Verify("reduced 3x2 grid");
    }
}
