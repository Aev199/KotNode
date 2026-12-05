using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public sealed class WalerCornerBranch
    {
        // Profiles are ordered from the outside of the corner toward the inside.
        public List<Guid> Beams { get; set; }=new List<Guid>();
        public string Reach { get; set; }="1600";
        public string Setback { get; set; }="0";
        public string RowGap { get; set; }="0";
    }

    public sealed class WalerCorner
    {
        public RigidPlacement Frame { get; set; }=new RigidPlacement();
        public string Angle { get; set; }="90";
        public WalerCornerBranch First { get; set; }=new WalerCornerBranch();
        public WalerCornerBranch Second { get; set; }=new WalerCornerBranch();
        public WalerCornerCovers Covers { get; set; }
        public bool HorizontalRows { get; set; }

        IEnumerable<Guid> Beams=>First.Beams.Concat(Second.Beams);
        internal IEnumerable<Guid> Members=>Beams.Concat((Covers?.Plates??Enumerable.Empty<Guid>()).Where(id=>id!=Guid.Empty));
        public bool ControlsPlacement(Guid id)=>Members.Contains(id);
        public bool PairsProfile(Guid id)=>Covers!=null&&Beams.Contains(id);

        internal bool RemoveReferences(HashSet<Guid> removed)
        {
            if(Beams.Any(removed.Contains))return true;
            if(Covers!=null)
                for(int i=0;i<Covers.Plates.Count;i++)
                    if(removed.Contains(Covers.Plates[i]))Covers.Plates[i]=Guid.Empty;
            return false;
        }

        internal Guid? MirrorProfileEdit(AssemblyMark mark,Guid edited,IBeamShape beam)
        {
            if(Covers==null)return null;
            var editedInstance=mark.Instances.SingleOrDefault(i=>i.PartId==edited&&Beams.Contains(i.Id));
            if(editedInstance==null)return null;
            int index=First.Beams.IndexOf(editedInstance.Id);
            var mateId=index>=0?Second.Beams[index]:First.Beams[Second.Beams.IndexOf(editedInstance.Id)];
            var mate=mark.Parts.Single(p=>p.Id==mark.Instances.Single(i=>i.Id==mateId).PartId);
            double length=mate.IBeam.Length;
            mate.IBeam=Json.Copy(beam);
            mate.IBeam.Length=length;
            if(mate.EndCuts!=null)mate.EndCuts.Start=null;
            return mate.Id;
        }

        internal void Validate(AssemblyMark mark)
        {
            Guard.Require(mark.Schema>=42&&Frame!=null&&First?.Beams?.Count>=1&&Second?.Beams?.Count>=1&&Guard.Text(Angle)&&
                (HorizontalRows?mark.Schema>=52:First.Beams.Count<=3&&Second.Beams.Count<=3),
                "Задайте обе ветви углового стыка. Свободный состав требует модели версии 52.");
            Frame.Validate();
            foreach(var branch in new[]{First,Second})
                Guard.Require(Guard.Text(branch.Reach)&&Guard.Text(branch.Setback)&&Guard.Text(branch.RowGap),
                    "Не заданы длина ветви, отступ от стыка или просвет между двутаврами.");
            var owned=new HashSet<Guid>(Members);
            Guard.Require(owned.Count==Members.Count(),"Деталь указана в нескольких рядах углового стыка.");
            Guard.Require(!(mark.WalerSplice?.ContainsAny(owned)??false)&&
                !(mark.PlacementRules?.Any(r=>r!=null&&owned.Contains(r.TargetInstanceId))??false)&&
                !(mark.EndPlaneLinks?.Any(r=>r!=null&&r.Start&&owned.Contains(r.MemberInstanceId))??false),
                "Положение двутавра или его торец одновременно управляется другим правилом.");
            foreach(var id in Beams)
            {
                var instance=mark.Instances.SingleOrDefault(i=>i.Id==id);
                Guard.Require(instance!=null,"Двутавр углового стыка отсутствует.");
                var part=mark.Parts.Single(p=>p.Id==instance.PartId);
                Guard.Require(part.Kind==PartKind.IBeam&&mark.Instances.Count(i=>i.PartId==part.Id)==1,
                    "Для каждого ряда углового стыка нужно отдельное определение двутавра.");
                Guard.Require(!(mark.Bindings?.Any(b=>b!=null&&b.PartId==part.Id&&
                    (b.Property=="IBeam.Length"||(b.Property??"").StartsWith("EndCuts.Start.",StringComparison.Ordinal)))??false),
                    "Длина двутавра или его торец уже управляется угловым стыком.");
            }
            Covers?.Validate(mark,this);
        }

        internal void Apply(AssemblyMark mark,IDictionary<string,double> values,SolveReport report)
        {
            Validate(mark);
            double angle=FormulaEngine.Evaluate(Angle,values);
            Guard.Require(angle>0&&angle<=180,"Угол между ветвями должен быть больше 0° и не больше 180°.");
            double radians=angle*Math.PI/180;
            var up=new Vector3(0,0,1);
            var bisector=new Vector3(Math.Cos(radians/2),Math.Sin(radians/2),0);
            var normal=bisector.Cross(up);
            PlaceBranch(mark,First,new Vector3(1,0,0),up,bisector,normal,1,values,report);
            PlaceBranch(mark,Second,new Vector3(Math.Cos(radians),Math.Sin(radians),0),up,bisector,normal,-1,values,report);
            Covers?.Apply(mark,this,bisector,normal,values,report);
        }

        void PlaceBranch(AssemblyMark mark,WalerCornerBranch branch,Vector3 along,Vector3 up,Vector3 bisector,
            Vector3 normal,int side,IDictionary<string,double> values,SolveReport report)
        {
            double reach=FormulaEngine.Evaluate(branch.Reach,values);
            double setback=FormulaEngine.Evaluate(branch.Setback,values);
            double rowGap=FormulaEngine.Evaluate(branch.RowGap,values);
            Guard.Require(reach>0&&setback>=0&&rowGap>=0,"Длина ветви должна быть положительной, отступы и просветы неотрицательными.");
            var across=up.Cross(along);
            double normalAlong=normal.Dot(along);
            Guard.Require(Math.Abs(normalAlong)>1e-9,"Плоскость стыка почти параллельна ветвям.");
            var instances=branch.Beams.Select(id=>mark.Instances.Single(i=>i.Id==id)).ToList();
            var parts=instances.Select(i=>mark.Parts.Single(p=>p.Id==i.PartId)).ToList();
            double edge=-(parts.Sum(p=>p.IBeam.Width)+rowGap*(parts.Count-1))/2;
            var plane=new RigidPlacement{Origin=Scale(normal,side*setback),AxisX=bisector,AxisY=up}.InParent(Frame);
            bool horizontalWeb=HorizontalRows||Covers!=null;
            var axisX=horizontalWeb?up:across;
            var axisY=horizontalWeb?Scale(across,-1):up;
            for(int i=0;i<parts.Count;i++)
            {
                var part=parts[i];
                double width=part.IBeam.Width;
                var center=horizontalWeb?Scale(up,edge+width/2):Scale(across,side*(edge+width/2));
                edge+=width+rowGap;
                double span=MemberEndCuts.Support(part,-normal.Dot(axisX)/normalAlong,-normal.Dot(axisY)/normalAlong);
                double joint=(side*setback-normal.Dot(center))/normalAlong;
                double stockStart=joint-span;
                Guard.Require(Guard.Finite(stockStart)&&reach>joint+span+1e-5,
                    "Стык выходит за длину ветви. Увеличьте длину либо измените угол или отступ.");
                var placement=new RigidPlacement{Origin=NodePlacement.Add(center,Scale(along,stockStart)),AxisX=axisX,AxisY=axisY}.InParent(Frame);
                part.IBeam.Length=reach-stockStart;
                if(part.EndCuts==null)part.EndCuts=new MemberEndTreatment();
                part.EndCuts.Start=MemberEndCuts.FromPlane(part,placement,plane,true);
                instances[i].Placement=placement;
                report.UpdatedParts++;
                report.UpdatedInstances++;
            }
        }

        internal static Vector3 Scale(Vector3 value,double factor)=>new Vector3(value.X*factor,value.Y*factor,value.Z*factor);
    }
}
