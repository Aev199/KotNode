using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Two supports bound the contour over the target's local Y range.
    // Vertex order is fixed: left-bottom, right-bottom, right-top, left-top.
    public sealed class PlateFitRule
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid TargetInstanceId { get; set; }
        public Guid LeftInstanceId { get; set; }
        public Guid RightInstanceId { get; set; }
        public PlateFace LeftFace { get; set; }=PlateFace.Top;
        public PlateFace RightFace { get; set; }=PlateFace.Bottom;
        public string Bottom { get; set; }="0";
        public string Top { get; set; }="300";
        public string LeftOffset { get; set; }="0";
        public string RightOffset { get; set; }="0";
    }

    public static class PlateFits
    {
        public static PlateFace[] SupportedFaces(PartDefinition support)
            =>support.Kind==PartKind.Pipe?new[]{PlateFace.PipeOutside}:EndPlaneLinks.SupportedFaces(support);

        internal static bool UsesPipe(PlateFitRule rule)
            =>rule.LeftFace==PlateFace.PipeOutside||rule.RightFace==PlateFace.PipeOutside;

        public static void Validate(AssemblyMark mark)
        {
            var rules=mark.PlateFits??new List<PlateFitRule>();
            Guard.Require(rules.Count<=1000&&(rules.Count==0||mark.Schema>=35),"Подгонка листа требует модели версии 35.");
            var ids=new HashSet<Guid>();var targets=new HashSet<Guid>();
            foreach(var r in rules)
            {
                Guard.Require(r!=null&&r.Id!=Guid.Empty&&ids.Add(r.Id)&&targets.Add(r.TargetInstanceId),"Повторная или повреждённая подгонка листа.");
                var target=mark.Instances.SingleOrDefault(i=>i.Id==r.TargetInstanceId);
                Guard.Require(target!=null&&r.LeftInstanceId!=target.Id&&r.RightInstanceId!=target.Id,"Не найден лист подгонки или он выбран собственной опорой.");
                var part=mark.Parts.Single(p=>p.Id==target.PartId);
                Guard.Require(part.Kind==PartKind.PolygonPlate&&part.PolygonPlate.Outer.Count==4,"Подгонка требует контурного листа с четырьмя исходными вершинами.");
                Guard.Require(mark.Instances.Count(i=>i.PartId==part.Id)==1,"Подгоняемый лист должен иметь отдельную позицию. Используйте NADETACH для копий.");
                Guard.Require(!(mark.PolygonBindings??new List<PolygonBinding>()).Any(b=>b.PartId==part.Id&&(b.Outer?.Count??0)>0),"Контур одновременно управляется формулами и опорными плоскостями.");
                Guard.Require(!UsesPipe(r)||mark.Schema>=39,"Подгонка по трубе требует модели версии 39.");
                Guard.Require(r.LeftFace!=PlateFace.PipeOutside||r.RightFace!=PlateFace.PipeOutside,
                    "Дуговая подгонка доступна только с одной стороны листа.");
                foreach(var pair in new[]{Tuple.Create(r.LeftInstanceId,r.LeftFace),Tuple.Create(r.RightInstanceId,r.RightFace)})
                {
                    var support=mark.Instances.SingleOrDefault(i=>i.Id==pair.Item1);
                    Guard.Require(support!=null,"Опора подгонки листа отсутствует.");
                    var definition=mark.Parts.Single(p=>p.Id==support.PartId);
                    if(pair.Item2==PlateFace.PipeOutside)
                        Guard.Require(definition.Kind==PartKind.Pipe,"Для наружной цилиндрической поверхности выберите трубу.");
                    else EndPlaneLinks.FacePlane(definition,pair.Item2);
                }
                Guard.Require(new[]{r.Bottom,r.Top,r.LeftOffset,r.RightOffset}.All(s=>!string.IsNullOrWhiteSpace(s)),"Не заданы границы или отступы подгонки.");
            }
        }

        static Func<double,double,double> Intercept(AssemblyMark mark,PartInstance target,Guid supportId,PlateFace face,double offset)
        {
            var support=mark.Instances.Single(i=>i.Id==supportId);
            Guard.Require(ArrayExclusions.IsActive(mark,supportId),"Опора подгонки листа исключена из массива.");
            var plane=EndPlaneLinks.FacePlane(mark.Parts.Single(p=>p.Id==support.PartId),face).InParent(support.Placement);
            var n=plane.AxisX.Cross(plane.AxisY);
            var z=target.Placement.AxisX.Cross(target.Placement.AxisY);
            double nx=n.Dot(target.Placement.AxisX);
            Guard.Require(Math.Abs(nx)>1e-7,"Опора не пересекает направление X листа. Измените ориентацию листа или выбранную грань.");
            var d=new Vector3(plane.Origin.X-target.Placement.Origin.X,plane.Origin.Y-target.Placement.Origin.Y,plane.Origin.Z-target.Placement.Origin.Z);
            double x0=(n.Dot(d)+offset)/nx;
            double byY=-n.Dot(target.Placement.AxisY)/nx;
            double byZ=-n.Dot(z)/nx;
            return (y,depth)=>x0+byY*y+byZ*depth;
        }

        static Func<double,double,double> Side(AssemblyMark mark,PartInstance target,Guid id,PlateFace face,
            bool left,double bottom,double top,double thickness,double offset,out PlatePipeEdge pipeEdge)
        {
            pipeEdge=null;
            if(face!=PlateFace.PipeOutside)return Intercept(mark,target,id,face,offset);
            var support=mark.Instances.Single(i=>i.Id==id);
            Guard.Require(ArrayExclusions.IsActive(mark,id),"Труба подгонки листа исключена из массива.");
            var definition=mark.Parts.Single(p=>p.Id==support.PartId);
            var cylinder=new PipeFitSurface(mark,target,support,definition,left,bottom,top,thickness,offset);
            pipeEdge=cylinder.Edge;
            return (y,depth)=>cylinder.X(y,depth);
        }

        internal static int Apply(AssemblyMark mark,IDictionary<string,double> values)
        {
            Validate(mark);int count=0;
            foreach(var r in mark.PlateFits??new List<PlateFitRule>())
            {
                var target=mark.Instances.Single(i=>i.Id==r.TargetInstanceId);
                if(!ArrayExclusions.IsActive(mark,target.Id))continue;
                double bottom=FormulaEngine.Evaluate(r.Bottom,values),top=FormulaEngine.Evaluate(r.Top,values);
                Guard.Require(top-bottom>1e-6,"Верхняя граница ребра должна быть выше нижней.");
                double left=FormulaEngine.Evaluate(r.LeftOffset,values),right=FormulaEngine.Evaluate(r.RightOffset,values);
                var shape=mark.Parts.Single(p=>p.Id==target.PartId).PolygonPlate;
                var leftX=Side(mark,target,r.LeftInstanceId,r.LeftFace,true,bottom,top,shape.Thickness,left,out var leftEdge);
                var rightX=Side(mark,target,r.RightInstanceId,r.RightFace,false,bottom,top,shape.Thickness,right,out var rightEdge);
                shape.PipeEdge=leftEdge??rightEdge;
                if(shape.PipeEdge!=null)mark.Schema=Math.Max(mark.Schema,shape.PipeEdge.MinimumSchema);
                double lb=leftX(bottom,0),lt=leftX(top,0);
                double rb=rightX(bottom,0),rt=rightX(top,0);
                Guard.Require(rb-lb>1e-6&&rt-lt>1e-6,"Опоры пересекаются в диапазоне ребра или выбраны в обратном порядке.");
                shape.Outer=new List<Point2>{new Point2(lb,bottom),new Point2(rb,bottom),new Point2(rt,top),new Point2(lt,top)};
                double leftShift=leftEdge?.Oblique!=null?0:leftX(bottom,shape.Thickness)-lb;
                double rightShift=rightEdge?.Oblique!=null?0:rightX(bottom,shape.Thickness)-rb;
                if(Math.Abs(leftShift)<PolygonChecks.Eps)leftShift=0;
                if(Math.Abs(rightShift)<PolygonChecks.Eps)rightShift=0;
                shape.SideBevel=leftShift==0&&rightShift==0?null:
                    new PlateSideBevel{LeftShift=leftShift,RightShift=rightShift};
                if(shape.SideBevel!=null)mark.Schema=Math.Max(mark.Schema,37);
                // Existing corner machining and holes keep their semantic identities.
                shape.Validate();count++;
            }
            return count;
        }

        internal static void RemoveReferencesTo(AssemblyMark mark,IEnumerable<Guid> ids)
        {
            var removed=new HashSet<Guid>(ids);
            mark.PlateFits?.RemoveAll(r=>removed.Contains(r.TargetInstanceId)||removed.Contains(r.LeftInstanceId)||removed.Contains(r.RightInstanceId));
        }
    }
}
