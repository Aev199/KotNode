using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace KotNode.Core
{
    public enum WalerSpliceLayout { Flanges, FlangesAndWeb, AlignedWebAndFlange, CenteredWithShims }

    [DataContract]
    public sealed class WalerSpliceRow
    {
        [DataMember]
        public Guid StartBeam { get; set; }
        [DataMember]
        public Guid EndBeam { get; set; }
        [DataMember]
        public Guid UpperPlate { get; set; }
        [DataMember]
        public Guid LowerPlate { get; set; }
        [DataMember]
        public Guid PositiveWebPlate { get; set; }
        [DataMember]
        public Guid NegativeWebPlate { get; set; }
        [DataMember(EmitDefaultValue=false)]
        public Guid UpperShim { get; set; }
        [DataMember(EmitDefaultValue=false)]
        public Guid LowerShim { get; set; }
        [DataMember(EmitDefaultValue=false)]
        public Guid PositiveWebShim { get; set; }
        [DataMember(EmitDefaultValue=false)]
        public Guid NegativeWebShim { get; set; }
        [DataMember]
        public string Station { get; set; }="0";
        [DataMember]
        public string Gap { get; set; }="10";
        [DataMember]
        public string FlangeInset { get; set; }="8";
        [DataMember]
        public string WebInset { get; set; }="8";

        internal IEnumerable<Guid> Shims => new[]{UpperShim,LowerShim,PositiveWebShim,NegativeWebShim};
        internal IEnumerable<Guid> Members => new[]{StartBeam,EndBeam,UpperPlate,LowerPlate,PositiveWebPlate,NegativeWebPlate}
            .Concat(Shims).Where(id=>id!=Guid.Empty);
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
        internal int MinimumSchema=>Layout==WalerSpliceLayout.CenteredWithShims?53:Layout==WalerSpliceLayout.Flanges?41:45;
        bool MatchesProfiles=>Layout==WalerSpliceLayout.Flanges||Layout==WalerSpliceLayout.FlangesAndWeb;

        internal static PartDefinition PartAt(AssemblyMark mark,Guid id)
        {
            var instance=mark.Instances.SingleOrDefault(i=>i.Id==id);
            Guard.Require(instance!=null,"Деталь продольного стыка пояса отсутствует.");
            return mark.Parts.Single(p=>p.Id==instance.PartId);
        }

        internal void Validate(AssemblyMark mark)
        {
            int minRows=Layout==WalerSpliceLayout.CenteredWithShims?1:2;
            int maxRows=Layout==WalerSpliceLayout.CenteredWithShims?12:3;
            Guard.Require(Rows!=null&&Rows.Count>=minRows&&Rows.Count<=maxRows&&Rows.All(r=>r!=null)&&Frame!=null,
                "Допустимое количество рядов продольного стыка: "+minRows+"–"+maxRows+".");
            Guard.Require(Enum.IsDefined(typeof(WalerSpliceLayout),Layout)&&mark.Schema>=MinimumSchema,
                "Продольный стык требует формата модели "+MinimumSchema+".");
            Frame.Validate();
            var members=Rows.SelectMany(r=>r.Members).ToList();
            Guard.Require(members.Distinct().Count()==members.Count,"Одна деталь указана в нескольких местах стыка.");
            var owned=new HashSet<Guid>(members);
            Guard.Require(!(mark.PlacementRules?.Any(r=>r!=null&&owned.Contains(r.TargetInstanceId))??false),
                "Положение детали стыка одновременно задано отдельным правилом размещения.");
            Guard.Require(!(mark.EndPlaneLinks?.Any(r=>r!=null&&owned.Contains(r.MemberInstanceId))??false),
                "Торец детали продольного стыка уже управляется общей геометрией пояса.");
            var partIds=new HashSet<Guid>();
            var shimParts=new HashSet<Guid>();
            foreach(var row in Rows)
            {
                var start=PartAt(mark,row.StartBeam);
                var end=PartAt(mark,row.EndBeam);
                var plate=PartAt(mark,row.LowerPlate);
                Guard.Require(start.Kind==PartKind.IBeam&&end.Kind==PartKind.IBeam&&
                    !start.UpperHalfBeam&&!end.UpperHalfBeam&&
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
                if(Layout==WalerSpliceLayout.CenteredWithShims)
                {
                    CheckShimPair(row.UpperShim,row.LowerShim);
                    CheckShimPair(row.PositiveWebShim,row.NegativeWebShim);
                }
                else Guard.Require(row.Shims.All(id=>id==Guid.Empty),"Прокладки требуют продольного перехода с совмещёнными осями.");
            }
            void CheckShimPair(Guid first,Guid second)
            {
                var shim=PartAt(mark,first);
                Guard.Require(shim.Kind==PartKind.RectangularPlate&&PartAt(mark,second).Id==shim.Id&&
                    partIds.Add(shim.Id)&&mark.Instances.Count(i=>i.PartId==shim.Id)==2,
                    "Для пары прокладок требуется отдельное определение прямоугольной пластины.");
                shimParts.Add(shim.Id);
            }
            Guard.Require(!(mark.Bindings?.Any(b=>b!=null&&partIds.Contains(b.PartId)&&
                (b.Property=="IBeam.Length"||b.Property=="Plate.Length"||shimParts.Contains(b.PartId)))??false),
                "Длина двутавра, ширина накладки и размеры прокладок уже управляются продольным стыком.");
        }

        // An explicit profile edit on either beam must affect the pair. The
        // solved lengths remain distinct on the two sides of the shifted joint.
        internal Guid? MirrorProfileEdit(AssemblyMark mark,Guid edited,IBeamShape beam)
        {
            if(!MatchesProfiles)return null;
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

        public bool PairsProfile(Guid id)=>MatchesProfiles&&Rows.Any(r=>r.StartBeam==id||r.EndBeam==id);

        internal void Apply(AssemblyMark mark,IDictionary<string,double> values,SolveReport report)
        {
            Validate(mark);
            double extent=FormulaEngine.Evaluate(HalfLength,values);
            double rowGap=FormulaEngine.Evaluate(RowGap,values);
            Guard.Require(extent>0&&rowGap>=0,"Длина пояса должна быть положительной, зазор между рядами неотрицательным.");
            bool transition=Layout==WalerSpliceLayout.AlignedWebAndFlange;
            bool centered=Layout==WalerSpliceLayout.CenteredWithShims;
            var ends=Rows.Select(r=>PartAt(mark,r.EndBeam)).ToList();
            var starts=Rows.Select(r=>PartAt(mark,r.StartBeam)).ToList();
            var shifts=starts.Select((p,i)=>transition?(p.IBeam.WebThickness-ends[i].IBeam.WebThickness)/2:0).ToList();
            var lefts=starts.Select((p,i)=>MatchesProfiles?-p.IBeam.Width/2:Math.Min(-p.IBeam.Width/2,shifts[i]-ends[i].IBeam.Width/2)).ToList();
            var widths=starts.Select((p,i)=>(MatchesProfiles?p.IBeam.Width/2:Math.Max(p.IBeam.Width/2,shifts[i]+ends[i].IBeam.Width/2))-lefts[i]).ToList();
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
                if(MatchesProfiles)end.IBeam=Json.Copy(start.IBeam);
                end.IBeam.Length=extent-endStart;
                double shift=shifts[index];
                double commonLeft=Math.Max(-start.IBeam.Width/2,shift-end.IBeam.Width/2);
                double commonRight=Math.Min(start.IBeam.Width/2,shift+end.IBeam.Width/2);
                cover.Length=commonRight-commonLeft-2*inset;
                Guard.Require(inset>=0&&cover.Length>1e-6,"Ряд "+(index+1)+": накладка не помещается на общей ширине полок.");
                double startDepth=start.IBeam.Height/2,endDepth=end.IBeam.Height/2;
                double depth=centered?Math.Max(startDepth,endDepth):startDepth;
                double center=edge-lefts[index];
                double endY=transition?endDepth-startDepth:0;
                double coverX=center+commonLeft+inset;
                // In a centered transition both beam origins are at the
                // joint, so the two cut planes can follow the stock ends.
                Place(mark,row.StartBeam,centered
                    ?new RigidPlacement{Origin=new Vector3(center,0,startEnd),AxisX=new Vector3(-1,0,0)}
                    :new RigidPlacement{Origin=new Vector3(center,0,-extent)});
                Place(mark,row.EndBeam,new RigidPlacement{Origin=new Vector3(center+shift,endY,endStart)});
                if(!transition)Place(mark,row.UpperPlate,CoverFrame(coverX,depth+cover.Thickness,coverStart));
                Place(mark,row.LowerPlate,CoverFrame(coverX,-depth,coverStart));
                if(centered)
                {
                    double shimStart=startDepth<endDepth?coverStart:endStart;
                    SetShims(mark,row.UpperShim,row.LowerShim,cover,gap,Math.Abs(startDepth-endDepth),
                        CoverFrame(coverX,depth,shimStart),CoverFrame(coverX,-Math.Min(startDepth,endDepth),shimStart),report);
                }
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
            bool centered=Layout==WalerSpliceLayout.CenteredWithShims;
            double margin=FormulaEngine.Evaluate(row.WebInset,values);
            double a=start.Height/2-BeamSection.FlangeAt(start,0)-start.RootRadius;
            double b=end.Height/2-BeamSection.FlangeAt(end,0)-end.RootRadius;
            double bottom=Math.Max(-a,endY-b)+margin;
            double top=Math.Min(a,endY+b)-margin;
            double z=CoverStart(joint,plate.Width,gap,length,index);
            double web=(centered?Math.Max(start.WebThickness,end.WebThickness):start.WebThickness)/2;
            // With centered rows a web cover can extend past the narrower
            // flange, as long as it stays inside the row's full envelope.
            double available=centered?Math.Max(start.Width,end.Width)/2-web:
                Math.Min(start.Width-start.WebThickness,end.Width-end.WebThickness)/2;
            Guard.Require(margin>=0&&top>bottom+1e-6&&plate.Thickness>0&&
                plate.Thickness<available,
                "Ряд "+(index+1)+": накладка стенки не помещается между полками.");
            plate.Length=top-bottom;
            // The plate extrusion points toward +X for both instances.
            RigidPlacement WebFrame(double x,double station)=>new RigidPlacement{Origin=new Vector3(x,bottom,station),
                AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)};
            Place(mark,row.PositiveWebPlate,WebFrame(center+web,z));
            if(row.NegativeWebPlate!=Guid.Empty)Place(mark,row.NegativeWebPlate,WebFrame(center-web-plate.Thickness,z));
            if(centered)
            {
                double inner=Math.Min(start.WebThickness,end.WebThickness)/2;
                double shimStart=start.WebThickness<end.WebThickness?z:joint+gap/2;
                SetShims(mark,row.PositiveWebShim,row.NegativeWebShim,plate,gap,web-inner,
                    WebFrame(center+inner,shimStart),WebFrame(center-web,shimStart),report);
            }
            report.UpdatedParts++;
            report.UpdatedInstances+=row.NegativeWebPlate==Guid.Empty?1:2;
        }

        void SetShims(AssemblyMark mark,Guid first,Guid second,RectangularPlateShape cover,double gap,double thickness,
            RigidPlacement firstFrame,RigidPlacement secondFrame,SolveReport report)
        {
            var a=mark.Instances.Single(i=>i.Id==first);
            var b=mark.Instances.Single(i=>i.Id==second);
            a.Inactive=b.Inactive=thickness<=1e-6;
            if(a.Inactive)return;
            var shim=PartAt(mark,first).Plate;
            shim.Length=cover.Length;
            shim.Width=(cover.Width-gap)/2;
            shim.Thickness=thickness;
            a.Placement=firstFrame.InParent(Frame);
            b.Placement=secondFrame.InParent(Frame);
            report.UpdatedParts++;
            report.UpdatedInstances+=2;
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
