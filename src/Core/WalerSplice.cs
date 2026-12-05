using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public sealed class WalerSpliceRow
    {
        public Guid StartBeam { get; set; }
        public Guid EndBeam { get; set; }
        public Guid UpperPlate { get; set; }
        public Guid LowerPlate { get; set; }
        public string Station { get; set; }="0";
        public string Gap { get; set; }="10";
        public string FlangeInset { get; set; }="8";

        internal IEnumerable<Guid> Members => new[]{StartBeam,EndBeam,UpperPlate,LowerPlate};
    }

    // Local Z follows the run, X stacks the profiles across flange widths,
    // and Y is the depth of the web. Frame is stored in node coordinates.
    public sealed class WalerSplice
    {
        public RigidPlacement Frame { get; set; }=new RigidPlacement();
        public string HalfLength { get; set; }="1200";
        public string RowGap { get; set; }="0";
        public List<WalerSpliceRow> Rows { get; set; }=new List<WalerSpliceRow>();

        internal static PartDefinition PartAt(AssemblyMark mark,Guid id)
        {
            var instance=mark.Instances.SingleOrDefault(i=>i.Id==id);
            Guard.Require(instance!=null,"Деталь продольного стыка пояса отсутствует.");
            return mark.Parts.Single(p=>p.Id==instance.PartId);
        }

        internal void Validate(AssemblyMark mark)
        {
            Guard.Require(mark.Schema>=41&&Rows!=null&&(Rows.Count==2||Rows.Count==3)&&
                Rows.All(r=>r!=null)&&Frame!=null,"Продольный стык требует двух или трёх рядов и формата модели 41.");
            Frame.Validate();
            var members=Rows.SelectMany(r=>r.Members).ToList();
            Guard.Require(members.Distinct().Count()==members.Count,"Одна деталь указана в нескольких местах стыка.");
            var owned=new HashSet<Guid>(members);
            Guard.Require(!(mark.PlacementRules?.Any(r=>r!=null&&owned.Contains(r.TargetInstanceId))??false),
                "Положение детали стыка одновременно задано отдельным правилом размещения.");
            Guard.Require(!(mark.EndPlaneLinks?.Any(r=>r!=null&&owned.Contains(r.MemberInstanceId))??false),
                "Торец детали продольного стыка уже управляется общей геометрией пояса.");
            var partIds=new HashSet<Guid>();
            foreach(var row in Rows)
            {
                var start=PartAt(mark,row.StartBeam);
                var end=PartAt(mark,row.EndBeam);
                var plate=PartAt(mark,row.UpperPlate);
                Guard.Require(start.Kind==PartKind.IBeam&&end.Kind==PartKind.IBeam&&
                    !MemberEndCuts.HasCuts(start)&&!MemberEndCuts.HasCuts(end),
                    "Для продольного стыка нужны двутавры с прямыми торцами.");
                Guard.Require(plate.Kind==PartKind.RectangularPlate&&PartAt(mark,row.LowerPlate).Id==plate.Id,
                    "Накладки ряда должны быть экземплярами одной прямоугольной детали.");
                Guard.Require(partIds.Add(start.Id)&&partIds.Add(end.Id)&&partIds.Add(plate.Id)&&
                    mark.Instances.Count(i=>i.PartId==start.Id)==1&&mark.Instances.Count(i=>i.PartId==end.Id)==1,
                    "Для каждого ряда стыка нужны независимые определения двутавров и накладок.");
            }
            Guard.Require(!(mark.Bindings?.Any(b=>b!=null&&partIds.Contains(b.PartId)&&
                (b.Property=="IBeam.Length"||b.Property=="Plate.Length"))??false),
                "Длина двутавра и ширина накладки уже управляются продольным стыком.");
        }

        // An explicit profile edit on either beam must affect the pair. The
        // solved lengths remain distinct on the two sides of the shifted joint.
        internal Guid? MirrorProfileEdit(AssemblyMark mark,Guid edited,IBeamShape beam)
        {
            foreach(var row in Rows)
            {
                var a=PartAt(mark,row.StartBeam);
                var b=PartAt(mark,row.EndBeam);
                var mate=a.Id==edited?b:b.Id==edited?a:null;
                if(mate==null)continue;
                double length=mate.IBeam.Length;
                mate.IBeam=Json.Copy(beam);
                mate.IBeam.Length=length;
                return mate.Id;
            }
            return null;
        }

        internal void Apply(AssemblyMark mark,IDictionary<string,double> values,SolveReport report)
        {
            Validate(mark);
            double extent=FormulaEngine.Evaluate(HalfLength,values);
            double rowGap=FormulaEngine.Evaluate(RowGap,values);
            Guard.Require(extent>0&&rowGap>=0,"Длина пояса должна быть положительной, зазор между рядами неотрицательным.");
            var widths=Rows.Select(r=>PartAt(mark,r.StartBeam).IBeam.Width).ToList();
            double edge=-(widths.Sum()+rowGap*(Rows.Count-1))/2;
            for(int index=0;index<Rows.Count;index++)
            {
                var row=Rows[index];
                var start=PartAt(mark,row.StartBeam);
                var end=PartAt(mark,row.EndBeam);
                var cover=PartAt(mark,row.UpperPlate).Plate;
                double joint=FormulaEngine.Evaluate(row.Station,values);
                double gap=FormulaEngine.Evaluate(row.Gap,values);
                double inset=FormulaEngine.Evaluate(row.FlangeInset,values);
                double startEnd=joint-gap/2,endStart=joint+gap/2;
                double coverStart=joint-cover.Width/2,coverEnd=joint+cover.Width/2;
                double flangeWidth=widths[index];
                Guard.Require(gap>=0&&coverStart>=-extent&&coverEnd<=extent&&cover.Width>gap+1e-6,
                    "Ряд "+(index+1)+": накладки должны перекрывать оба торца и помещаться в длине пояса.");
                Guard.Require(inset>=0&&2*inset<flangeWidth-1e-6,
                    "Ряд "+(index+1)+": отступ накладки превышает ширину полки.");
                start.IBeam.Length=startEnd+extent;
                end.IBeam=Json.Copy(start.IBeam);
                end.IBeam.Length=extent-endStart;
                cover.Length=flangeWidth-2*inset;
                double depth=start.IBeam.Height/2;
                double center=edge+flangeWidth/2;
                Place(mark,row.StartBeam,new RigidPlacement{Origin=new Vector3(center,0,-extent)});
                Place(mark,row.EndBeam,new RigidPlacement{Origin=new Vector3(center,0,endStart)});
                Place(mark,row.UpperPlate,CoverFrame(edge+inset,depth+cover.Thickness,coverStart));
                Place(mark,row.LowerPlate,CoverFrame(edge+inset,-depth,coverStart));
                edge+=flangeWidth+rowGap;
                report.UpdatedParts+=3;
                report.UpdatedInstances+=4;
            }
        }

        RigidPlacement CoverFrame(double x,double y,double z)
            =>new RigidPlacement{Origin=new Vector3(x,y,z),AxisX=new Vector3(1,0,0),AxisY=new Vector3(0,0,1)};

        void Place(AssemblyMark mark,Guid id,RigidPlacement local)
            =>mark.Instances.Single(i=>i.Id==id).Placement=local.InParent(Frame);

        public bool ControlsPlacement(Guid instanceId)=>Rows.Any(r=>r.Members.Contains(instanceId));

        internal bool ContainsAny(HashSet<Guid> instances)
            =>Rows.Any(r=>r.Members.Any(instances.Contains));
    }
}
