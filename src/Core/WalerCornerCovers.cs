using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // One cover per matched pair of horizontal webs.
    public sealed class WalerCornerCovers
    {
        public List<Guid> Plates { get; set; }=new List<Guid>();
        public string OverlapA { get; set; }="100";
        public string OverlapB { get; set; }="100";
        public string FlangeClearance { get; set; }="8";
        public string Thickness { get; set; }="12";

        internal void Validate(AssemblyMark mark,WalerCorner corner)
        {
            Guard.Require(mark.Schema>=44&&Plates!=null&&Plates.Count==corner.First.Beams.Count&&
                Plates.Count==corner.Second.Beams.Count,"Монтажные накладки требуют парных рядов и формата модели 44.");
            Guard.Require(new[]{OverlapA,OverlapB,FlangeClearance,Thickness}.All(Guard.Text),"Не заданы размеры монтажной накладки.");
            foreach(var id in Plates.Where(id=>id!=Guid.Empty))
            {
                var part=Part(mark,id);
                Guard.Require(part.Kind==PartKind.RectangularPlate&&mark.Instances.Count(i=>i.PartId==part.Id)==1,
                    "Для каждой монтажной накладки нужна отдельная прямоугольная деталь.");
                Guard.Require(!(mark.Bindings?.Any(b=>b!=null&&b.PartId==part.Id&&
                    (b.Property??"").StartsWith("Plate.",StringComparison.Ordinal))??false),
                    "Размеры монтажной накладки уже управляются угловым стыком.");
            }
        }

        internal void Apply(AssemblyMark mark,WalerCorner corner,Vector3 tangent,Vector3 normal,
            IDictionary<string,double> values,SolveReport report)
        {
            double overlapA=FormulaEngine.Evaluate(OverlapA,values);
            double overlapB=FormulaEngine.Evaluate(OverlapB,values);
            double inset=FormulaEngine.Evaluate(FlangeClearance,values);
            double t=FormulaEngine.Evaluate(Thickness,values);
            double a=FormulaEngine.Evaluate(corner.First.Setback,values)+overlapA;
            double b=FormulaEngine.Evaluate(corner.Second.Setback,values)+overlapB;
            Guard.Require(overlapA>0&&overlapB>0&&inset>=0&&t>0,"Накладке требуется нахлёст на обе ветви и положительная толщина.");
            for(int i=0;i<Plates.Count;i++)
            {
                if(Plates[i]==Guid.Empty)continue;
                var first=Part(mark,corner.First.Beams[i]);
                var second=Part(mark,corner.Second.Beams[i]);
                var p1=Instance(mark,corner.First.Beams[i]).Placement.RelativeTo(corner.Frame);
                var p2=Instance(mark,corner.Second.Beams[i]).Placement.RelativeTo(corner.Frame);
                double z=p1.Origin.Z+first.IBeam.WebThickness/2;
                Guard.Require(Math.Abs(z-p2.Origin.Z-second.IBeam.WebThickness/2)<1e-6,
                    "Ряд "+(i+1)+": верхние грани стенок разнесены по высоте. Согласуйте профили и просветы ветвей.");
                Guard.Require(t<=Math.Min(first.IBeam.Width-first.IBeam.WebThickness,
                    second.IBeam.Width-second.IBeam.WebThickness)/2,"Толщина накладки выходит за высоту полок этого ряда.");
                double halfWidth=Math.Min(AvailableHalfWidth(first.IBeam,p1,tangent,normal,a,inset),
                    AvailableHalfWidth(second.IBeam,p2,tangent,normal,b,inset));
                Guard.Require(Guard.Finite(halfWidth)&&halfWidth>1e-5,"Ряд "+(i+1)+": накладка с заданным нахлёстом не помещается между полками.");
                CheckReach(first,p1,tangent,normal,a,halfWidth);
                CheckReach(second,p2,tangent,normal,-b,halfWidth);
                var plate=Part(mark,Plates[i]).Plate;
                plate.Length=2*halfWidth;
                plate.Width=a+b;
                plate.Thickness=t;
                var origin=NodePlacement.Add(WalerCorner.Scale(tangent,-halfWidth),WalerCorner.Scale(normal,a));
                origin.Z=z;
                Instance(mark,Plates[i]).Placement=new RigidPlacement{Origin=origin,AxisX=tangent,
                    AxisY=WalerCorner.Scale(normal,-1)}.InParent(corner.Frame);
                report.UpdatedParts++;
                report.UpdatedInstances++;
            }
        }

        static double AvailableHalfWidth(IBeamShape shape,RigidPlacement beam,Vector3 tangent,Vector3 normal,double reach,double clearance)
        {
            double betweenFlanges=shape.Height/2-BeamSection.FlangeAt(shape,0)-shape.RootRadius-clearance;
            return (betweenFlanges-reach*Math.Abs(normal.Dot(beam.AxisY)))/Math.Abs(tangent.Dot(beam.AxisY));
        }

        static void CheckReach(PartDefinition part,RigidPlacement beam,Vector3 tangent,Vector3 normal,double edge,double halfWidth)
        {
            foreach(double side in new[]{-1.0,1.0})
            {
                var point=NodePlacement.Add(WalerCorner.Scale(normal,edge),WalerCorner.Scale(tangent,side*halfWidth));
                var delta=new Vector3(point.X-beam.Origin.X,point.Y-beam.Origin.Y,0);
                var across=delta.Dot(beam.AxisY);
                var along=delta.Dot(beam.AxisX.Cross(beam.AxisY));
                Guard.Require(along<MemberEndCuts.Z(part,false,part.IBeam.WebThickness/2,across)-1e-5,
                    "Монтажная накладка выходит за дальний торец двутавра.");
            }
        }

        static PartInstance Instance(AssemblyMark mark,Guid id)
        {
            var instance=mark.Instances.SingleOrDefault(i=>i.Id==id);
            Guard.Require(instance!=null,"Деталь монтажной накладки отсутствует.");
            return instance;
        }
        static PartDefinition Part(AssemblyMark mark,Guid id)=>mark.Parts.Single(p=>p.Id==Instance(mark,id).PartId);
    }
}
