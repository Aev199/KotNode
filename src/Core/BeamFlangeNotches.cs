using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum BeamWing { UpperPositive=0, UpperNegative=1, LowerPositive=2, LowerNegative=3 }
    public sealed class BeamFlangeNotch
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public BeamWing Wing { get; set; }
        public bool FromStart { get; set; }=true;
        public double Offset { get; set; }
        public double Length { get; set; }
        public double Width { get; set; }
    }
    public sealed class BeamNotchZone
    {
        public double Start { get; internal set; }
        public double End { get; internal set; }
        public List<BeamFlangeNotch> Active { get; internal set; }=new List<BeamFlangeNotch>();
    }
    public static class BeamFlangeNotches
    {
        const double E=1e-7;
        public static bool HasCuts(PartDefinition part)=>part.FlangeNotches!=null&&part.FlangeNotches.Count>0;
        public static double Start(IBeamShape beam,BeamFlangeNotch cut)
        {double z=cut.FromStart?cut.Offset:beam.Length-cut.Offset-cut.Length;return Math.Abs(z)<=E?0:z;}
        public static double End(IBeamShape beam,BeamFlangeNotch cut)
        {double z=cut.FromStart?cut.Offset+cut.Length:beam.Length-cut.Offset;return Math.Abs(z-beam.Length)<=E?beam.Length:z;}
        public static bool Upper(BeamWing wing)=>wing==BeamWing.UpperPositive||wing==BeamWing.UpperNegative;
        public static bool Positive(BeamWing wing)=>wing==BeamWing.UpperPositive||wing==BeamWing.LowerPositive;
        public static string BindingPrefix(Guid id)=>"IBeam.FlangeNotches."+id.ToString("N")+".";
        public static List<Point2> Rectangle(IBeamShape beam,BeamFlangeNotch cut)
        {
            double x0=Positive(cut.Wing)?beam.Width/2-cut.Width:-beam.Width/2;
            double x1=Positive(cut.Wing)?beam.Width/2:-beam.Width/2+cut.Width;
            double thickness=BeamSection.FlangeAt(beam,beam.Width/2-cut.Width);
            double y0=Upper(cut.Wing)?beam.Height/2-thickness:-beam.Height/2;
            double y1=Upper(cut.Wing)?beam.Height/2:-beam.Height/2+thickness;
            return new List<Point2>{new Point2(x0,y0),new Point2(x1,y0),new Point2(x1,y1),new Point2(x0,y1)};
        }
        public static void Validate(PartDefinition part)
        {
            if(!HasCuts(part))return;
            Guard.Require(part.Kind==PartKind.IBeam&&part.IBeam!=null,"Местные вырезы полок доступны только для двутавра.");
            var beam=part.IBeam;Guard.Require(part.FlangeNotches.Count<=16,"Допустимо не более 16 местных вырезов двутавра.");
            var ids=new HashSet<Guid>();
            double free=(beam.Width-beam.WebThickness)/2-beam.RootRadius;
            double safeStart=MemberEndCuts.Intercept(part,true)+MemberEndCuts.Support(part,MemberEndCuts.SlopeX(part.EndCuts?.Start),MemberEndCuts.SlopeY(part.EndCuts?.Start));
            double safeEnd=MemberEndCuts.Intercept(part,false)-MemberEndCuts.Support(part,MemberEndCuts.SlopeX(part.EndCuts?.End),MemberEndCuts.SlopeY(part.EndCuts?.End));
            foreach(var cut in part.FlangeNotches)
            {
                Guard.Require(cut!=null&&cut.Id!=Guid.Empty&&ids.Add(cut.Id)&&Enum.IsDefined(typeof(BeamWing),cut.Wing),"Неверный или повторный местный вырез полки.");
                Guard.Require(Guard.Finite(cut.Offset)&&cut.Offset>=0&&Guard.Positive(cut.Length)&&Guard.Positive(cut.Width)&&cut.Length>E&&cut.Width>E,"Неверные размеры местного выреза.");
                Guard.Require(cut.Width<free-E,"Вырез должен оставлять зазор до стенки и корневого скругления двутавра.");
                double a=Start(beam,cut),b=End(beam,cut);
                Guard.Require(Guard.Finite(a)&&Guard.Finite(b)&&a>=0&&b<=beam.Length,"Вырез выходит за длину заготовки.");
                Guard.Require((safeStart<=E||a>safeStart+E)&&(safeEnd>=beam.Length-E||b<safeEnd-E),"Местный вырез не должен касаться зоны фактической подрезки торца.");
            }
            foreach(var group in part.FlangeNotches.GroupBy(c=>c.Wing))
            {
                var sorted=group.OrderBy(c=>Start(beam,c)).ToList();
                for(int i=1;i<sorted.Count;i++)Guard.Require(Start(beam,sorted[i])>End(beam,sorted[i-1])+E,"Вырезы одной стороны полки не должны пересекаться или соприкасаться.");
            }
        }
        public static List<BeamNotchZone> Zones(PartDefinition part)
        {
            Validate(part);var beam=part.IBeam;
            var cuts=part.FlangeNotches??new List<BeamFlangeNotch>();
            var bounds=new List<double>();
            foreach(double z in cuts.SelectMany(c=>new[]{Start(beam,c),End(beam,c)}).Concat(new[]{0.0,beam.Length}).OrderBy(v=>v))
                if(bounds.Count==0||z-bounds.Last()>E)bounds.Add(z);
            var zones=new List<BeamNotchZone>();
            for(int i=0;i<bounds.Count-1;i++)
            {
                double mid=bounds[i]+(bounds[i+1]-bounds[i])/2;
                zones.Add(new BeamNotchZone{Start=bounds[i],End=bounds[i+1],Active=cuts.Where(c=>Start(beam,c)<mid&&End(beam,c)>mid).ToList()});
            }
            return zones;
        }
    }
}
