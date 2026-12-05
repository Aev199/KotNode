using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public static partial class NodeFamilyLibrary
    {
        static string Mm(double value)=>value.ToString("R",CultureInfo.InvariantCulture);

        static void FamilyInput(AssemblyMark mark,string name,string label,double value,string group,string unit="мм")
            =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,Value=value,Group=group,Unit=unit});

        static void FamilyFormula(AssemblyMark mark,string name,string label,string formula,string group)
            =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,Formula=formula,Group=group});

        static void FamilyMeasure(AssemblyMark mark,PartInstance beam,string name,string dimension,string label)
            =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,BeamPartId=beam.PartId,BeamDimension=dimension,Group="Сечения"});

        static void FamilyBind(AssemblyMark mark,PartInstance part,string property,string formula)
            =>mark.Bindings.Add(new PartBinding{PartId=part.PartId,Property=property,Formula=formula});

        static void FamilyPlace(AssemblyMark mark,PartInstance part,string x,string y,string z,string rx="0",string ry="0",string rz="0")
            =>mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.OffsetFromPart,TargetInstanceId=part.Id,
                ExprX=x,ExprY=y,ExprZ=z,ExprRotXDeg=rx,ExprRotYDeg=ry,ExprRotZDeg=rz});

        static PartInstance AddWalerBeam(AssemblyMark mark,string name,string profile,double length)
            =>mark.AddPart(new PartDefinition{Name=name,Material="С255",Kind=PartKind.IBeam,
                IBeam=BeamCatalog.Create(profile,length)},new RigidPlacement());

        public static NodeFamilyTemplate CreateReferenceCorner(int reference,IEnumerable<string> profilesA=null,IEnumerable<string> profilesB=null)
        {
            bool stiffened=reference==18||reference==19;
            if(reference<18||reference>21)throw new ArgumentOutOfRangeException(nameof(reference));
            var a=(profilesA??Enumerable.Repeat("55Б1",2)).ToArray();
            var b=(profilesB??a).ToArray();
            Guard.Require(a.Length>0&&b.Length>0,"Укажите профили обеих ветвей.");
            double plateLength=reference==20?460:reference==21?435:410;
            double angle=reference==18?90:reference==19?115:reference==20?155:145;
            string position=reference==20?"8":reference==21?"9":"5";
            var mark=new AssemblyMark{Schema=52,Code="РД-"+reference,Name="Угловой стык распределительного пояса, узел "+reference};
            var corner=new WalerCorner{Angle="Angle",HorizontalRows=true};
            FamilyInput(mark,"Angle","Угол между ветвями",angle,"Стык","град");
            FamilyInput(mark,"Cover_length","Длина прямоугольной накладки",plateLength,"Накладки");
            FamilyInput(mark,"Cover_width","Ширина прямоугольной накладки",200,"Накладки");
            FamilyInput(mark,"Plate_t","Толщина накладок и рёбер",10,"Накладки");
            FamilyInput(mark,"Cover_offset","Смещение накладки вдоль плоскости стыка",0,"Накладки");
            if(stiffened)
            {
                FamilyInput(mark,"Gusset_length","Длина заготовки углового листа",reference==18?300:425,"Накладки");
                FamilyInput(mark,"Gusset_width","Ширина заготовки углового листа",reference==18?300:275,"Накладки");
            }
            foreach(var branch in new[]{corner.First,corner.Second})
            {
                bool first=branch==corner.First;
                string suffix=first?"A":"B";
                string label=first?"Ветвь А":"Ветвь Б";
                branch.Reach="Reach_"+suffix;branch.Setback="Setback_"+suffix;branch.RowGap="Gap_"+suffix;
                FamilyInput(mark,branch.Reach,"Длина ветви",2200,label);
                FamilyInput(mark,branch.Setback,"Отступ от плоскости стыка",0,label);
                FamilyInput(mark,branch.RowGap,"Просвет между рядами",0,label);
                foreach(var code in first?a:b)
                {
                    string row=(branch.Beams.Count+1).ToString();
                    var beam=AddWalerBeam(mark,label+", двутавр "+row,code,2200);
                    branch.Beams.Add(beam.Id);
                    if(first)
                    {
                        FamilyMeasure(mark,beam,"A_B"+row,"Width","Ширина полок ряда "+row+" ветви А");
                        FamilyMeasure(mark,beam,"A_S"+row,"WebThickness","Толщина стенки ряда "+row+" ветви А");
                    }
                    if(row=="1"&&stiffened)
                        FamilyMeasure(mark,beam,"H_"+suffix,"Height","Высота первой балки "+label);
                }
            }
            var widths=Enumerable.Range(1,a.Length).Select(i=>"A_B"+i).ToList();
            FamilyFormula(mark,"Pack_A","Высота пакета ветви А",string.Join(" + ",widths)+" + "+(a.Length-1)+" * Gap_A","Стык");
            string Level(int i)=>"-Pack_A / 2 + ("+widths[i]+" + A_S"+(i+1)+") / 2"+
                (i==0?"":" + "+string.Join(" + ",widths.Take(i))+" + "+i+" * Gap_A");

            var cover=mark.AddPart(new PartDefinition{Name="Монтажная накладка",Position=position,IncludeInSpec=true,
                SpecificationSection="Детали углового стыка",Kind=PartKind.RectangularPlate,Material="С245",
                Plate=new RectangularPlateShape{Length=plateLength,Width=200,Thickness=10}},new RigidPlacement());
            FamilyBind(mark,cover,"Plate.Length","Cover_length");
            FamilyBind(mark,cover,"Plate.Width","Cover_width");
            FamilyBind(mark,cover,"Plate.Thickness","Plate_t");
            if(a.Length==1)
            {
                FamilyPlace(mark,cover,"(Cover_offset - Cover_length / 2) * cos(Angle / 2) + Cover_width / 2 * sin(Angle / 2)",
                    "(Cover_offset - Cover_length / 2) * sin(Angle / 2) - Cover_width / 2 * cos(Angle / 2)",
                    "-A_S1 / 2 - Plate_t","0","0","Angle / 2");
            }
            else
                FamilyPlace(mark,cover,"(Cover_offset - Cover_length / 2) * cos(Angle / 2) + Cover_width / 2 * sin(Angle / 2)",
                    "(Cover_offset - Cover_length / 2) * sin(Angle / 2) - Cover_width / 2 * cos(Angle / 2)",
                    Level(0),"0","0","Angle / 2");
            var upper=mark.CopyInstance(cover.Id);
            FamilyPlace(mark,upper,"(Cover_offset - Cover_length / 2) * cos(Angle / 2) + Cover_width / 2 * sin(Angle / 2)",
                "(Cover_offset - Cover_length / 2) * sin(Angle / 2) - Cover_width / 2 * cos(Angle / 2)",
                Level(a.Length-1),"0","0","Angle / 2");

            if(stiffened)
            {
                var gusset=mark.AddPart(new PartDefinition{Name="Угловой лист",Position=reference==18?"6":"7",IncludeInSpec=true,
                    SpecificationSection="Детали углового стыка",Kind=PartKind.PolygonPlate,Material="С245",
                    PolygonPlate=new PolygonPlateShape
                    {
                        Thickness=10,MassBasis=PlateMassBasis.ExplicitRectangle,BlankLength=425,BlankWidth=300,
                        Outer=new List<Point2>{new Point2(0,0),new Point2(300,0),new Point2(0,275)}
                    }},new RigidPlacement());
                FamilyBind(mark,gusset,"PolygonPlate.BlankLength","Gusset_length");
                FamilyBind(mark,gusset,"PolygonPlate.BlankWidth","Gusset_width");
                FamilyBind(mark,gusset,"PolygonPlate.Thickness","Plate_t");
                FamilyFormula(mark,"G_y","Вылет углового листа","min(Gusset_width, Gusset_length * 0.95 / max(0.001, abs(cos(Angle) / sin(Angle))))","Накладки");
                FamilyFormula(mark,"G_x","Координата кромки углового листа","G_y * cos(Angle) / sin(Angle)","Накладки");
                mark.PolygonBindings.Add(new PolygonBinding{PartId=gusset.PartId,Outer=new List<VertexExpr>
                {
                    new VertexExpr{ExprX="0",ExprY="0"},
                    new VertexExpr{ExprX="Gusset_length + min(0, G_x)",ExprY="0"},
                    new VertexExpr{ExprX="G_x",ExprY="G_y"}
                }});
                for(int i=0;i<a.Length;i++)
                {
                    var plate=i==0?gusset:mark.CopyInstance(gusset.Id);
                    FamilyPlace(mark,plate,"(H_B / 2 + H_A / 2 * cos(Angle)) / sin(Angle)","H_A / 2",Level(i));
                }
            }

            mark.WalerCorner=corner;
            ParametricEngine.Solve(mark);
            return new NodeFamilyTemplate
            {
                CornerReference=reference,Mark=mark,Name=mark.Name,Category="Стыки поясов",
                Description="Раздельные пакеты А и Б. Привязки накладок и угловых листов идут по стенкам ветви А.",
                Views=new List<FamilyViewTemplate>{PlanView(),SideView("Вид сбоку")}
            };
        }

        static FamilyViewTemplate PlanView()
            =>new FamilyViewTemplate{Name="План",Hidden=true,OffsetX=3000,OffsetY=1000,ShowTitle=true};

        static FamilyViewTemplate SideView(string name)
            =>new FamilyViewTemplate{Name=name,Frame=new RigidPlacement{AxisY=new Vector3(0,0,1)},
                Hidden=true,OffsetX=3000,OffsetY=-1400,ShowTitle=true};

        static PartInstance AddReferenceSeat(AssemblyMark mark,string profile,bool included)
        {
            double length=profile=="55Б1"?690:640;
            var seat=mark.AddPart(new PartDefinition
            {
                Name="Опорный столик",Kind=PartKind.IBeam,UpperHalfBeam=true,Material="С245",IncludeInSpec=included,
                Position=included?"1":"",SpecificationSection=included?"Опорные столики":null,
                IBeam=BeamCatalog.Create(profile,length)
            },new RigidPlacement());
            FamilyInput(mark,"Seat_length","Длина заготовки столика",length,"Столик");
            FamilyInput(mark,"Seat_runout","Укорочение нижней кромки",240,"Столик");
            FamilyMeasure(mark,seat,"Seat_h","Height","Высота полного сечения заготовки");
            FamilyBind(mark,seat,"IBeam.Length","Seat_length");
            FamilyBind(mark,seat,"EndCuts.End.AngleYDeg","atan(2 * Seat_runout / Seat_h)");
            return seat;
        }

        public static NodeFamilyTemplate CreateReferenceSeat(string profile)
        {
            var mark=new AssemblyMark{Schema=52,Code="РД-СТ-"+profile,Name="Опорный столик из "+profile};
            var seat=AddReferenceSeat(mark,profile,true);
            FamilyPlace(mark,seat,"0","0","0","90","0","90");
            ParametricEngine.Solve(mark);
            return new NodeFamilyTemplate{Mark=mark,Name=mark.Name,Category="Опирание на ограждение",
                Description="Отдельная марка. Масса по длине полной заготовки из прокатного двутавра.",
                Views=new List<FamilyViewTemplate>{PlanView(),SideView("Вид сбоку")}};
        }

        public static NodeFamilyTemplate CreateReferenceWall(int reference,IEnumerable<string> profiles=null)
        {
            if(reference!=22&&reference!=23)throw new ArgumentOutOfRangeException(nameof(reference));
            int count=reference==22?2:3;
            var codes=(profiles??Enumerable.Repeat("50Б1",count)).ToArray();
            Guard.Require(codes.Length>0,"Укажите профиль пояса.");
            var mark=new AssemblyMark{Schema=52,Code="РД-"+reference,Name="Пояс у трубы ограждения, узел "+reference};
            FamilyInput(mark,"L_beam","Длина фрагмента пояса",900,"Пояс");
            FamilyInput(mark,"Wall_D","Диаметр трубы ограждения",530,"Ограждение");
            FamilyInput(mark,"Link_length","Длина заготовки опорного листа",180,"Опорные листы");
            FamilyInput(mark,"Link_height","Высота опорного листа",count*220,"Опорные листы");
            FamilyInput(mark,"Link_spacing","Расстояние между плоскостями листов",300,"Опорные листы");
            FamilyInput(mark,"Link_t","Толщина опорного листа",10,"Опорные листы");
            var widths=Enumerable.Range(1,codes.Length).Select(i=>"B"+i).ToList();
            FamilyFormula(mark,"Stack","Высота пакета",string.Join(" + ",widths),"Пояс");
            FamilyFormula(mark,"Link_span","Высота листа","max(Link_height, Stack)","Опорные листы");
            FamilyFormula(mark,"Wall_root","Вылет до внешней плоскости листа","sqrt((Wall_D / 2)^2 - ((Link_spacing + Link_t) / 2)^2)","Ограждение");
            FamilyFormula(mark,"Link_shift","Скос по толщине","sqrt((Wall_D / 2)^2 - ((Link_spacing - Link_t) / 2)^2) - Wall_root","Опорные листы");

            for(int i=0;i<codes.Length;i++)
            {
                string n=(i+1).ToString();
                var beam=AddWalerBeam(mark,"Двутавр пояса, ряд "+n,codes[i],900);
                FamilyMeasure(mark,beam,"H"+n,"Height","Высота сечения ряда "+n);
                FamilyMeasure(mark,beam,"B"+n,"Width","Ширина полок ряда "+n);
                FamilyBind(mark,beam,"IBeam.Length","L_beam");
                string elevation="-Stack / 2 + B"+n+" / 2"+(i==0?"":" + "+string.Join(" + ",widths.Take(i)));
                FamilyPlace(mark,beam,"-L_beam / 2","H"+n+" / 2",elevation,"0","90");
            }

            var pipe=mark.AddPart(new PartDefinition{Name="Труба ограждения",Material="С245",Kind=PartKind.Pipe,
                Pipe=new PipeShape{OuterDiameter=530,Thickness=8,Length=2600}},new RigidPlacement());
            FamilyBind(mark,pipe,"Pipe.OuterDiameter","Wall_D");
            FamilyPlace(mark,pipe,"0","-Link_length - Wall_root","-1300");

            var plate=mark.AddPart(new PartDefinition{Name="Опорный лист пояса",Position=(reference-21).ToString(),
                IncludeInSpec=true,Kind=PartKind.PolygonPlate,Material="С245",SpecificationSection="Связи с ограждением",
                PolygonPlate=new PolygonPlateShape
                {
                    Thickness=10,MassBasis=PlateMassBasis.ExplicitRectangle,BlankLength=180,BlankWidth=count*220,
                    Outer=new List<Point2>{new Point2(-180,0),new Point2(0,0),new Point2(0,count*220),new Point2(-180,count*220)}
                }},new RigidPlacement());
            var mate=mark.CopyInstance(plate.Id);
            FamilyBind(mark,plate,"PolygonPlate.Thickness","Link_t");
            FamilyBind(mark,plate,"PolygonPlate.BlankLength","Link_length");
            FamilyBind(mark,plate,"PolygonPlate.BlankWidth","Link_span");
            FamilyBind(mark,plate,"PolygonPlate.SideBevel.LeftShift","Link_shift");
            mark.PolygonBindings.Add(new PolygonBinding{PartId=plate.PartId,Outer=new List<VertexExpr>
            {
                new VertexExpr{ExprX="-Link_length",ExprY="0"},new VertexExpr{ExprX="0",ExprY="0"},
                new VertexExpr{ExprX="0",ExprY="Link_span"},new VertexExpr{ExprX="-Link_length",ExprY="Link_span"}
            }});
            FamilyPlace(mark,plate,"-(Link_spacing + Link_t) / 2","0","-Link_span / 2","90","0","90");
            FamilyPlace(mark,mate,"(Link_spacing + Link_t) / 2","0","Link_span / 2","-90","0","90");

            string seatProfile=codes.All(c=>c=="55Б1")?"55Б1":"50Б1";
            var seat=AddReferenceSeat(mark,seatProfile,false);
            FamilyPlace(mark,seat,"0","-Link_length - Wall_root + Wall_D / 2","-Stack / 2 - Seat_h / 2");
            // Local Z runs toward the waler and local Y is vertical.
            mark.PlacementRules.Last().ExprRotXDeg="90";
            mark.PlacementRules.Last().ExprRotZDeg="180";

            var section=new FamilyViewTemplate{Name="Разрез 2-2",IsSection=true,FullCut=true,Hidden=false,
                Frame=new RigidPlacement{Origin=new Vector3(0,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)},
                OffsetX=5200,OffsetY=1000,ShowTitle=true};

            ParametricEngine.Solve(mark);
            return new NodeFamilyTemplate{WallReference=reference,Mark=mark,Name=mark.Name,Category="Опирание на ограждение",
                Description="Два опорных листа пояса с выравниванием по задним полкам. Столик показан как смежная деталь.",
                Views=new List<FamilyViewTemplate>{PlanView(),section}};
        }
    }
}
