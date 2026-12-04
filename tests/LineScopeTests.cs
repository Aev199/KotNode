using System;
using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
static class LineScopeTests
{
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS line scope: "+name);}
    internal static void Run()
    {
        HiddenArray();
        var instance=Guid.NewGuid();
        ParametricProjection.Curve2 Span(double a,double b,bool hidden=false)=>new ParametricProjection.Curve2{InstanceId=instance,SourceKey="edge",X0=a*1000,X1=b*1000,SourceFrom=a,SourceTo=b,Hidden=hidden};
        var old=new List<ParametricProjection.Curve2>{Span(0,.3),Span(.3,.7,true),Span(.7,1)};
        var selected=ViewLineOverrides.Chain(old).Single(c=>!c.Hidden&&c.Segments[0].SourceFrom==0);
        var segment=ViewLineOverrides.CreateForChain(selected,ViewLineMode.Suppressed,false,Guid.NewGuid());
        var raw=new List<ParametricProjection.Curve2>{Span(0,.35),Span(.35,.7,true),Span(.7,1)};
        var remaining=ViewLineOverrides.Apply(raw,Json.Copy(segment),true,out var missing);
        Check(missing==0&&!remaining.Any(c=>!c.Hidden&&c.SourceFrom<.7),"Segment follows a moved occlusion boundary without a resurrected 50 mm stub");
        Check(remaining.Any(c=>c.Hidden)&&remaining.Any(c=>c.SourceFrom==.7),"other hidden and disconnected visible parts remain intact");
        var fragment=ViewLineOverrides.CreateRangeForChain(selected,ViewLineMode.Suppressed,.2,.8,false,Guid.NewGuid());
        var exact=ViewLineOverrides.Apply(raw,fragment,true,out _);
        Check(Math.Abs(exact.Sum(ViewLineOverrides.CurveLength)-820)<1e-6,"Fragment keeps exact authored bounds after occlusion changes");
        var mixed=segment.Concat(ViewLineOverrides.CreateRangeForChain(selected,ViewLineMode.Visible,.2,.8,false,Guid.NewGuid())).ToList();
        Check(Math.Abs(ViewLineOverrides.Apply(raw,mixed,true,out _).Where(c=>!c.Hidden&&c.SourceTo<.7).Sum(ViewLineOverrides.CurveLength)-180)<1e-6,"a later explicit fragment override takes precedence over dynamic suppression");
        var edge=ViewLineOverrides.CreateForChain(selected,ViewLineMode.Suppressed,true,Guid.NewGuid());
        Check(ViewLineOverrides.Apply(raw,edge,true,out _).Count==0,"Edge suppresses the entire physical source including hidden pieces");
        var wholeRaw=new[]{Span(0,1)};
        var prior=new ViewLineOverride{InstanceId=instance,SourceKey="edge",From=.3,To=.7,Mode=ViewLineMode.Hidden,Scope=ViewLineScope.Fragment};
        var composed=ViewLineOverrides.Apply(wholeRaw,new[]{prior}.Concat(segment),true,out _);
        Check(composed.Any(c=>!c.Hidden&&c.SourceFrom==.7)&&composed.Any(c=>c.Hidden),"Segment respects boundaries introduced by an earlier manual Hidden fragment");
        var hiddenSelection=ViewLineOverrides.Chain(ViewLineOverrides.Apply(wholeRaw,new[]{prior},true,out _)).Single(c=>c.Hidden);
        var suppressHidden=ViewLineOverrides.CreateForChain(hiddenSelection,ViewLineMode.Suppressed,false,Guid.NewGuid());
        Check(Math.Abs(ViewLineOverrides.Apply(wholeRaw,new[]{prior}.Concat(suppressHidden),true,out _).Sum(ViewLineOverrides.CurveLength)-600)<1e-6,"a manually hidden segment can be selected and suppressed again");
        var legacy=Json.Copy(segment);legacy.ForEach(r=>r.Scope=ViewLineScope.Legacy);
        Check(ViewLineOverrides.Apply(raw,legacy,true,out _).Any(c=>Math.Abs(c.SourceFrom-.3)<1e-8),"legacy mixed-mode records are not silently expanded");
        var forceHidden=ViewLineOverrides.CreateForChain(selected,ViewLineMode.Hidden,false,Guid.NewGuid());
        var hiddenFallback=ViewLineOverrides.Apply(new[]{Span(0,1,true)},forceHidden,false,out missing);
        Check(missing==0&&hiddenFallback.Count==1&&hiddenFallback[0].Hidden,
            "Hidden fallback remains explicit when automatic hidden lines are off");
        var suppressFirst=new ViewLineOverride{InstanceId=instance,SourceKey="edge",Mode=ViewLineMode.Suppressed,Scope=ViewLineScope.Edge};
        var suppressed=ViewLineOverrides.Apply(wholeRaw,new[]{suppressFirst}.Concat(forceHidden),true,out missing);
        Check(missing==1&&suppressed.Count==0,"Hidden fallback respects earlier suppression");
        var covered=new[]{Span(0,1,true)};
        int waiting=0;
        Check(ViewLineOverrides.Apply(covered,segment,true,out missing,reportInactiveSegment:r=>waiting++).Count==1&&missing==0&&waiting==1,
            "changed HLR state leaves suppression inactive without a false lost-reference error");
        Check(ViewLineOverrides.Apply(old,segment,true,out missing).All(c=>c.Hidden||c.SourceFrom>=.7)&&missing==0,
            "inactive suppression resumes when the authored visible segment returns");
        // Real curved/occluded source: diameter changes alter tessellation and HLR
        // partitions. A selected segment must follow the current chain, not old cuts.
        var family=NodeFamilyLibrary.BuiltIn()[0];var mark=family.Mark;ParametricEngine.Solve(mark);
        var before=ParametricProjection.BuildStable(mark,family.Views[0].Frame,false,true).Curves;
        var changed=Json.Copy(mark);changed.Parameters.Single(p=>p.Name=="D").Value+=200;ParametricEngine.Solve(changed);
        var after=ParametricProjection.BuildStable(changed,family.Views[0].Frame,false,true).Curves;
        var chain=ViewLineOverrides.Chain(before).First(c=>ViewLineOverrides.HasSource(c)&&c.SourceKey.Contains("rim")&&!c.Hidden);
        var mask=ViewLineOverrides.CreateForChain(chain,ViewLineMode.Suppressed,false,Guid.NewGuid());
        var result=ViewLineOverrides.Apply(after,mask,true,out _);
        var target=after.Where(c=>c.InstanceId==chain.InstanceId&&c.SourceKey==chain.SourceKey&&!c.Hidden).ToList();
        Check(target.Count>0&&result.Count(c=>c.InstanceId==chain.InstanceId&&c.SourceKey==chain.SourceKey&&!c.Hidden)<target.Count,"suppression survives real pipe diameter and facet-count changes");
    }
    static void HiddenArray()
    {
        var m=new AssemblyMark{Schema=31};
        var seed=m.AddPart(new PartDefinition{Name="Anchor",Kind=PartKind.Rebar,
            Rebar=new RebarShape{Diameter=20,BendRadii=new List<double>{90},Points=new List<Vector3>{new Vector3(0,0,0),new Vector3(-120,0,0),new Vector3(-986,0,-500)}}},new RigidPlacement());
        var array=new PlacementRule{Kind=PlacementRuleKind.RectangularArray,TargetInstanceId=seed.Id,ExprX="300",ExprY="300",ExprCount="5",ExprCountY="4"};
        m.PlacementRules.Add(array);ParametricEngine.Solve(m);
        var frame=new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
        var raw=ParametricProjection.BuildStable(m,frame,false,true).Curves;
        var selected=ViewLineOverrides.Chain(raw).Where(c=>c.InstanceId==seed.Id).ToList();
        Check(selected.Count>0,"inclined anchor grid exposes selectable front-row segments");
        var view=Guid.NewGuid();
        var rules=selected.SelectMany(ch=>ViewLineOverrides.CreateForChain(ch,ViewLineMode.Hidden,false,Guid.NewGuid()))
            .Select(line=>new AnnotationRule{OwnerViewId=view,SourceInstanceId=seed.Id,Scope=new AnnotationScope{Kind=AnnotationScopeKind.Array,ArrayRuleId=array.Id},Template=new AnnotationTemplate{Line=line}}).ToList();
        void Verify(string name)
        {
            var projection=ParametricProjection.BuildStable(m,frame,false,true);
            var expanded=AnnotationRules.Expand(m,view,Json.Copy(rules),false).Lines;
            int merged=0;
            var result=ViewLineOverrides.Apply(projection.Curves,expanded,true,out var missing,m,
                coincidentSources:projection.CoincidentSources,reportNoProjection:r=>merged++);
            Check(missing==0&&merged>0&&result.Count>0&&result.All(c=>c.Hidden),name);
            var visibleOnly=ViewLineOverrides.Apply(projection.Curves,expanded,false,out missing,m,
                coincidentSources:projection.CoincidentSources);
            Check(missing==0&&visibleOnly.Count>0&&visibleOnly.All(c=>c.Hidden),"explicit Hidden remains drawn with automatic hidden lines disabled: "+name);
            var broken=Json.Copy(expanded[0]);broken.SourceKey="missing-edge";
            ViewLineOverrides.Apply(projection.Curves,new[]{broken},true,out missing,m,coincidentSources:projection.CoincidentSources);
            Check(missing==1,"coincident source accounting still reports genuinely lost source: "+name);
        }
        Verify("Segment Hidden on whole 5x4 anchor grid has no false lost edits");
        array=m.PlacementRules.Single();array.ExprCount="3";array.ExprCountY="2";ParametricEngine.Solve(m);
        Check(m.Instances.Count==6,"array actually reduces to six anchors");
        Verify("saved Segment Hidden rules survive grid reduction to 3x2");
        array=m.PlacementRules.Single();array.ExprCount="5";array.ExprCountY="4";ParametricEngine.Solve(m);
        Check(m.Instances.Count==20,"array actually restores twenty anchors");
        Verify("saved Segment Hidden rules survive grid restoration to 5x4");
    }

}
