using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum WalerSpliceLayout { Flanges, FlangesAndWeb, AlignedWebAndFlange }

    public sealed class WalerSpliceRow
    {
        public Guid StartBeam { get; set; }
        public Guid EndBeam { get; set; }
        public Guid UpperPlate { get; set; }
        public Guid LowerPlate { get; set; }
        public Guid PositiveWebPlate { get; set; }
        public Guid NegativeWebPlate { get; set; }
        public string Station { get; set; }="0";
        public string Gap { get; set; }="10";
        public string FlangeInset { get; set; }="8";
        public string WebInset { get; set; }="8";

        internal IEnumerable<Guid> Members => new[]{StartBeam,EndBeam,UpperPlate,LowerPlate,PositiveWebPlate,NegativeWebPlate}.Where(id=>id!=Guid.Empty);
    }

    // Local Z follows the run, X stacks the profiles across flange widths,
    // and Y is the depth of the web. Frame is stored in node coordinates.
    public sealed class WalerSplice
    {
        public RigidPlacement Frame { get; set; }=new RigidPlacement();
        public string HalfLength { get; set; }="1200";
        public string RowGap { get; set; }="0";
        public List<WalerSpliceRow> Rows { get; set; }=new List<WalerSpliceRow>();
        public WalerSpliceLayout Layout { get; set; }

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
            Guard.Require(Enum.IsDefined(typeof(WalerSpliceLayout),Layout)&&(Layout==WalerSpliceLayout.Flanges||mark.Schema>=45),
                "Накладки стенок и переходы требуют формата модели 45.");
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
                var plate=PartAt(mark,row.LowerPlate);
                Guard.Require(start.Kind==PartKind.IBeam&&end.Kind==PartKind.IBeam&&
                    !MemberEndCuts.HasCuts(start)&&!MemberEndCuts.HasCuts(end),
                    "Для продольного стыка нужны двутавры с прямыми торцами.");
                bool transition=Layout==WalerSpliceLayout.AlignedWebAndFlange;
                bool web=Layout!=WalerSpliceLayout.Flanges;
                Guard.Require(plate.Kind==PartKind.RectangularPlate&&(transition?row.UpperPlate==Guid.Empty:PartAt(mark,row.UpperPlate).Id==plate.Id),
                    "Неверный комплект накладок полок ряда.");
                Guard.Require(partIds.Add(start.Id)&&partIds.Add(end.Id)&&partIds.Add(plate.Id)&&
                    mark.Instances.Count(i=>i.PartId==start.Id)==1&&mark.Instances.Count(i=>i.PartId==end.Id)==1,
                    "Для каждого ряда стыка нужны независимые определения двутавров и накладок.");
                if(web)
                {
                    var webPlate=PartAt(mark,row.PositiveWebPlate);
                    Guard.Require(webPlate.Kind==PartKind.RectangularPlate&&partIds.Add(webPlate.Id)&&
                        (transition?row.NegativeWebPlate==Guid.Empty:PartAt(mark,row.NegativeWebPlate).Id==webPlate.Id),
                        "Неверный комплект накладок стенки ряда.");
                }
                else Guard.Require(row.PositiveWebPlate==Guid.Empty&&row.NegativeWebPlate==Guid.Empty,"Выбранный тип стыка не содержит накладок стенки.");
            }
            Guard.Require(!(mark.Bindings?.Any(b=>b!=null&&partIds.Contains(b.PartId)&&
                (b.Property=="IBeam.Length"||b.Property=="Plate.Length"))??false),
                "Длина двутавра и ширина накладки уже управляются продольным стыком.");
        }

        // An explicit profile edit on either beam must affect the pair. The
        // solved lengths remain distinct on the two sides of the shifted joint.
        internal Guid? MirrorProfileEdit(AssemblyMark mark,Guid edited,IBeamShape beam)
        {
            if(Layout==WalerSpliceLayout.AlignedWebAndFlange)return null;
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

        public bool PairsProfile(Guid id)=>Layout!=WalerSpliceLayout.AlignedWebAndFlange&&Rows.Any(r=>r.StartBeam==id||r.EndBeam==id);

        internal void Apply(AssemblyMark mark,IDictionary<string,double> values,SolveReport report)
        {
            Validate(mark);
            double extent=FormulaEngine.Evaluate(HalfLength,values);
            double rowGap=FormulaEngine.Evaluate(RowGap,values);
            Guard.Require(extent>0&&rowGap>=0,"Длина пояса должна быть положительной, зазор между рядами неотрицательным.");
            bool transition=Layout==WalerSpliceLayout.AlignedWebAndFlange;
            var ends=Rows.Select(r=>PartAt(mark,r.EndBeam)).ToList();
            var starts=Rows.Select(r=>PartAt(mark,r.StartBeam)).ToList();
            var shifts=starts.Select((p,i)=>transition?(p.IBeam.WebThickness-ends[i].IBeam.WebThickness)/2:0).ToList();
            var lefts=starts.Select((p,i)=>transition?Math.Min(-p.IBeam.Width/2,shifts[i]-ends[i].IBeam.Width/2):-p.IBeam.Width/2).ToList();
            var widths=starts.Select((p,i)=>(transition?Math.Max(p.IBeam.Width/2,shifts[i]+ends[i].IBeam.Width/2):p.IBeam.Width/2)-lefts[i]).ToList();
            double edge=-(widths.Sum()+rowGap*(Rows.Count-1))/2;
            for(int index=0;index<Rows.Count;index++)
            {
                var row=Rows[index];
                var start=starts[index];
                var end=ends[index];
                var cover=PartAt(mark,row.LowerPlate).Plate;
                double joint=FormulaEngine.Evaluate(row.Station,values);
                double gap=FormulaEngine.Evaluate(row.Gap,values);
                double inset=FormulaEngine.Evaluate(row.FlangeInset,values);
                double startEnd=joint-gap/2,endStart=joint+gap/2;
                double coverStart=CoverStart(joint,cover.Width,gap,extent,index);
                start.IBeam.Length=startEnd+extent;
                if(!transition)end.IBeam=Json.Copy(start.IBeam);
                end.IBeam.Length=extent-endStart;
                double shift=shifts[index];
                double commonLeft=Math.Max(-start.IBeam.Width/2,shift-end.IBeam.Width/2);
                double commonRight=Math.Min(start.IBeam.Width/2,shift+end.IBeam.Width/2);
                cover.Length=commonRight-commonLeft-2*inset;
                Guard.Require(inset>=0&&cover.Length>1e-6,"Ряд "+(index+1)+": накладка не помещается на общей ширине полок.");
                double depth=start.IBeam.Height/2;
                double center=edge-lefts[index];
                double endY=(end.IBeam.Height-start.IBeam.Height)/2;
                Place(mark,row.StartBeam,new RigidPlacement{Origin=new Vector3(center,0,-extent)});
                Place(mark,row.EndBeam,new RigidPlacement{Origin=new Vector3(center+shift,endY,endStart)});
                if(!transition)Place(mark,row.UpperPlate,CoverFrame(center+commonLeft+inset,depth+cover.Thickness,coverStart));
                Place(mark,row.LowerPlate,CoverFrame(center+commonLeft+inset,-depth,coverStart));
                if(Layout!=WalerSpliceLayout.Flanges)
                    PlaceWeb(mark,row,start.IBeam,end.IBeam,endY,center,joint,gap,extent,index,values,report);
                edge+=widths[index]+rowGap;
                report.UpdatedParts+=3;
                report.UpdatedInstances+=transition?3:4;
            }
        }

        static double CoverStart(double joint,double length,double gap,double extent,int row)
        {
            double start=joint-length/2;
            Guard.Require(gap>=0&&start>=-extent&&joint+length/2<=extent&&length>gap+1e-6,
                "Ряд "+(row+1)+": накладки должны перекрывать оба торца и помещаться в длине пояса.");
            return start;
        }

        void PlaceWeb(AssemblyMark mark,WalerSpliceRow row,IBeamShape start,IBeamShape end,double endY,double center,
            double joint,double gap,double length,int index,IDictionary<string,double> values,SolveReport report)
        {
            var plate=PartAt(mark,row.PositiveWebPlate).Plate;
            double margin=FormulaEngine.Evaluate(row.WebInset,values);
            double a=start.Height/2-BeamSection.FlangeAt(start,0)-start.RootRadius;
            double b=end.Height/2-BeamSection.FlangeAt(end,0)-end.RootRadius;
            double bottom=Math.Max(-a,endY-b)+margin;
            double top=Math.Min(a,endY+b)-margin;
            double z=CoverStart(joint,plate.Width,gap,length,index);
            Guard.Require(margin>=0&&top>bottom+1e-6&&plate.Thickness>0&&
                plate.Thickness<Math.Min(start.Width-start.WebThickness,end.Width-end.WebThickness)/2,
                "Ряд "+(index+1)+": накладка стенки не помещается между полками.");
            plate.Length=top-bottom;
            double web=start.WebThickness/2;
            // The plate extrusion points toward +X for both instances.
            void At(Guid id,double x)=>Place(mark,id,new RigidPlacement{Origin=new Vector3(x,bottom,z),
                AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)});
            At(row.PositiveWebPlate,center+web);
            if(row.NegativeWebPlate!=Guid.Empty)At(row.NegativeWebPlate,center-web-plate.Thickness);
            report.UpdatedParts++;
            report.UpdatedInstances+=row.NegativeWebPlate==Guid.Empty?1:2;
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
