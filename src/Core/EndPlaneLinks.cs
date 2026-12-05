using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Semantic support planes, independent of tessellation and CAD subentity indices.
    // Original type/property names are retained for family JSON compatibility.
    public enum PlateFace
    {
        Bottom=0, Top=1, XMin=2, XMax=3, YMin=4, YMax=5,
        BeamUpperOuter=100, BeamLowerOuter=101, BeamUpperInner=102,
        BeamLowerInner=103, BeamWebPositive=104, BeamWebNegative=105,
        BeamUpperInnerPositive=106, BeamUpperInnerNegative=107, BeamLowerInnerPositive=108, BeamLowerInnerNegative=109,
        PipeOutside=200 // Used by plate fitting only; not a support plane.
    }
    public sealed class EndPlaneLink
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid MemberInstanceId { get; set; }
        public bool Start { get; set; }
        // Support instance: a plate or I-beam (legacy JSON name).
        public Guid PlateInstanceId { get; set; }
        public PlateFace Face { get; set; }=PlateFace.Top;
        public string OffsetFormula { get; set; }="0";
    }
    public static class EndPlaneLinks
    {
        public static PlateFace[] SupportedFaces(PartDefinition support)
        {
            Guard.Require(support!=null,"Не задана опорная деталь.");
            switch(support.Kind)
            {
                case PartKind.RectangularPlate:return new[]{PlateFace.Bottom,PlateFace.Top,PlateFace.XMin,PlateFace.XMax,PlateFace.YMin,PlateFace.YMax};
                case PartKind.PolygonPlate:return new[]{PlateFace.Bottom,PlateFace.Top};
                case PartKind.IBeam:
                    if(support.IBeam!=null&&support.IBeam.FlangeSlope!=0)return new[]{PlateFace.BeamUpperOuter,PlateFace.BeamLowerOuter,PlateFace.BeamUpperInnerPositive,PlateFace.BeamUpperInnerNegative,PlateFace.BeamLowerInnerPositive,PlateFace.BeamLowerInnerNegative,PlateFace.BeamWebPositive,PlateFace.BeamWebNegative};
                    return new[]{PlateFace.BeamUpperOuter,PlateFace.BeamLowerOuter,PlateFace.BeamUpperInner,PlateFace.BeamLowerInner,PlateFace.BeamWebPositive,PlateFace.BeamWebNegative};
                default:throw new System.IO.InvalidDataException("Опорой должен быть плоский лист или двутавр.");
            }
        }
        public static bool HasBeamSupport(AssemblyMark mark)
            =>(mark.EndPlaneLinks??new List<EndPlaneLink>()).Any(l=>l!=null&&SupportedBeamFace(l.Face));
        static bool SupportedBeamFace(PlateFace face)=>face>=PlateFace.BeamUpperOuter&&face<=PlateFace.BeamLowerInnerNegative;
        public static RigidPlacement FacePlane(PartDefinition plate,PlateFace face)
        {
            Guard.Require(Enum.IsDefined(typeof(PlateFace),face),"Неизвестная грань пластины.");
            Guard.Require(SupportedFaces(plate).Contains(face),"Выбранная плоскость недоступна для типа опорной детали.");
            if(plate.Kind==PartKind.IBeam)
            {
                var beam=plate.IBeam;
                Guard.Require(beam!=null,"Не задано сечение опорного двутавра.");beam.Validate();
                if(face>=PlateFace.BeamUpperInnerPositive)
                {
                    bool upper=face==PlateFace.BeamUpperInnerPositive||face==PlateFace.BeamUpperInnerNegative;
                    bool pos=face==PlateFace.BeamUpperInnerPositive||face==PlateFace.BeamLowerInnerPositive;
                    double slope=beam.FlangeSlope*(pos?1:-1)*(upper?1:-1),len=Math.Sqrt(1+slope*slope);
                    double inner=beam.Height/2-BeamSection.FlangeAt(beam,0);
                    return new RigidPlacement{Origin=new Vector3(0,upper?inner:-inner,0),AxisX=new Vector3(1/len,slope/len,0),AxisY=new Vector3(0,0,upper?1:-1)};
                }
                // Z is the beam axis; X spans flange width, Y spans section height.
                double y;bool positive;
                switch(face)
                {
                    case PlateFace.BeamWebPositive:return new RigidPlacement{Origin=new Vector3(beam.WebThickness/2,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
                    case PlateFace.BeamWebNegative:return new RigidPlacement{Origin=new Vector3(-beam.WebThickness/2,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,-1)};
                    case PlateFace.BeamUpperOuter:y=beam.Height/2;positive=true;break;
                    case PlateFace.BeamLowerOuter:y=-beam.Height/2;positive=false;break;
                    case PlateFace.BeamUpperInner:y=beam.Height/2-beam.FlangeThickness;positive=false;break;
                    default:y=-beam.Height/2+beam.FlangeThickness;positive=true;break;
                }
                return new RigidPlacement{Origin=new Vector3(0,y,0),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,positive?-1:1)};
            }
            double t=plate.Kind==PartKind.RectangularPlate?plate.Plate.Thickness:plate.PolygonPlate.Thickness;
            switch(face)
            {
                case PlateFace.Bottom:return new RigidPlacement{AxisY=new Vector3(0,-1,0)};
                case PlateFace.Top:return new RigidPlacement{Origin=new Vector3(0,0,t)};
                case PlateFace.XMin:return new RigidPlacement{AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,-1)};
                case PlateFace.XMax:return new RigidPlacement{Origin=new Vector3(plate.Plate.Length,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
                case PlateFace.YMin:return new RigidPlacement{AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};
                default:return new RigidPlacement{Origin=new Vector3(0,plate.Plate.Width,0),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,-1)};
            }
        }
        public static void Validate(AssemblyMark mark)
        {
            var keys=new HashSet<string>();var ids=new HashSet<Guid>();
            foreach(var link in mark.EndPlaneLinks??new List<EndPlaneLink>())
            {
                Guard.Require(link!=null&&link.Id!=Guid.Empty&&ids.Add(link.Id),"Неверная или повторная связь торца.");
                var member=mark.Instances.SingleOrDefault(i=>i.Id==link.MemberInstanceId);
                var plate=mark.Instances.SingleOrDefault(i=>i.Id==link.PlateInstanceId);
                Guard.Require(member!=null&&plate!=null&&member.Id!=plate.Id,"Связь торца ссылается на отсутствующую деталь.");
                var part=mark.Parts.Single(p=>p.Id==member.PartId);
                Guard.Require(part.Kind==PartKind.Pipe||part.Kind==PartKind.IBeam,"Связать торец можно только у трубы или двутавра.");
                Guard.Require(mark.Instances.Count(i=>i.PartId==part.Id)==1,"Связанный торец требует отдельной детали. Сначала используйте NADETACH для копий позиции.");
                Guard.Require(keys.Add(part.Id+":"+link.Start),"Для одного торца задано несколько опорных плоскостей.");
                Guard.Require(!(mark.Bindings??new List<PartBinding>()).Any(b=>b.PartId==part.Id&&(b.Property??"").StartsWith(link.Start?"EndCuts.Start.":"EndCuts.End.",StringComparison.Ordinal)),"Торец одновременно управляется опорной плоскостью и формулами углов/отступа.");
                Guard.Require(!string.IsNullOrWhiteSpace(link.OffsetFormula),"Не задан отступ от опорной плоскости.");
                FacePlane(mark.Parts.Single(p=>p.Id==plate.PartId),link.Face);
            }
        }
        public static void ClearDerivedCuts(AssemblyMark mark)
        {
            Validate(mark);
            foreach(var link in mark.EndPlaneLinks??new List<EndPlaneLink>())
            {
                var inst=mark.Instances.Single(i=>i.Id==link.MemberInstanceId);
                var part=mark.Parts.Single(p=>p.Id==inst.PartId);
                if(part.EndCuts!=null){if(link.Start)part.EndCuts.Start=null;else part.EndCuts.End=null;}
            }
        }
        public static int Apply(AssemblyMark mark,IDictionary<string,double> values)
        {
            Validate(mark);int count=0;
            foreach(var link in mark.EndPlaneLinks??new List<EndPlaneLink>())
            {
                if(!ArrayExclusions.IsActive(mark,link.MemberInstanceId))continue;
                Guard.Require(ArrayExclusions.IsActive(mark,link.PlateInstanceId),"Опора связи торца исключена из массива.");
                var member=mark.Instances.Single(i=>i.Id==link.MemberInstanceId);
                var plate=mark.Instances.Single(i=>i.Id==link.PlateInstanceId);
                var part=mark.Parts.Single(p=>p.Id==member.PartId);
                var local=FacePlane(mark.Parts.Single(p=>p.Id==plate.PartId),link.Face);
                double offset=FormulaEngine.Evaluate(link.OffsetFormula,values);
                var normal=local.AxisX.Cross(local.AxisY);
                local.Origin=NodePlacement.Add(local.Origin,new Vector3(normal.X*offset,normal.Y*offset,normal.Z*offset));
                var cut=MemberEndCuts.FromPlane(part,member.Placement,local.InParent(plate.Placement),link.Start);
                if(part.EndCuts==null)part.EndCuts=new MemberEndTreatment();
                if(link.Start)part.EndCuts.Start=cut;else part.EndCuts.End=cut;
                count++;
            }
            return count;
        }
        internal static void RemoveReferencesTo(AssemblyMark mark,IEnumerable<Guid> ids)
        {
            var removed=new HashSet<Guid>(ids);
            mark.EndPlaneLinks?.RemoveAll(l=>removed.Contains(l.MemberInstanceId)||removed.Contains(l.PlateInstanceId));
        }
        internal static void RequireCopyable(AssemblyMark mark,PartInstance source)
        {
            Guard.Require(!(mark.EndPlaneLinks??new List<EndPlaneLink>()).Any(l=>l.MemberInstanceId==source.Id),"Копирование связанной детали требует удаления связи торца (NATRIM → Clear). Копирование целого семейства поддерживается.");
        }
    }
}
