using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public static partial class NodeFamilyLibrary
    {
        sealed class PlanBrace
        {
            public double Angle, LevelSpacing, RibPitch;
            public int Stations, ShortAcross, ShortAlong, LongAcross, LongAlong, GussetThickness, ShortPosition, LongPosition;

            public PlanBrace(double angle,double levelSpacing,double ribPitch,int stations,int shortAcross,int shortAlong,
                int longAcross,int longAlong,int thickness,int shortPosition,int longPosition)
            {
                Angle=angle;LevelSpacing=levelSpacing;RibPitch=ribPitch;Stations=stations;
                ShortAcross=shortAcross;ShortAlong=shortAlong;LongAcross=longAcross;LongAlong=longAlong;
                GussetThickness=thickness;ShortPosition=shortPosition;LongPosition=longPosition;
            }
        }

        public static NodeFamilyTemplate CreateReferenceBrace(int reference,IEnumerable<string> profiles=null)
        {
            switch(reference)
            {
                case 4: return BuildReferenceBrace(4,profiles??Enumerable.Repeat("55Б1",2),720,1630,830,16,300,105,12,20,6,7);
                case 5: return BuildReferenceBrace(5,profiles??Enumerable.Repeat("50Б1",3),720,1630,810,12,180,100,8,15,8,9);
                case 6: return BuildReferenceBrace(6,profiles??Enumerable.Repeat("55Б1",3),820,1740,935,12,240,105,14,15,10,11);
                case 10: return BuildReferenceBrace(10,profiles??Enumerable.Repeat("50Б1",2),720,1820,780,14,280,95,12,0,7,8,
                    new PlanBrace(45,120,400,4,350,350,270,600,8,5,6));
                case 11: return BuildReferenceBrace(11,profiles??Enumerable.Repeat("55Б1",4),920,2350,980,10,160,105,14,0,11,12,
                    new PlanBrace(40,300,450,5,400,400,280,700,10,9,10));
                case 12: return BuildReferenceBrace(12,profiles??Enumerable.Repeat("55Б1",2),630,1680,690,12,230,105,12,0,15,16,
                    new PlanBrace(40,120,450,4,300,300,220,530,8,13,14));
                default: throw new ArgumentOutOfRangeException(nameof(reference));
            }
        }

        static NodeFamilyTemplate BuildReferenceBrace(int reference,IEnumerable<string> profiles,int diameter,
            int plateLength,int plateHeight,int plateThickness,int ribHeight,int heelHeight,int ribThickness,
            int angle,int platePosition,int ribPosition,PlanBrace oblique=null)
        {
            var sections=profiles.Select(profile=>BeamCatalog.Create(profile,2400)).ToList();
            Guard.Require(sections.Count>0,"Укажите хотя бы один профиль пояса.");
            bool planOblique=oblique!=null;
            string member=planOblique?"распорки":"подкоса";
            var mark=new AssemblyMark{Schema=51,Code="РД-"+reference,
                Name=(planOblique?"Косое примыкание распорки":"Подкос")+" к распределительному поясу, узел "+reference};
            string Number(double n)=>n.ToString("R",CultureInfo.InvariantCulture);
            void Input(string name,string label,double value,string group="Общие",string unit="мм")
                =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,Value=value,Group=group,Unit=unit});
            void Formula(string name,string label,string expression,string group="Общие")
                =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,Formula=expression,Group=group});
            void Measure(PartInstance beam,string name,string dimension,string label)
                =>mark.Parameters.Add(new MarkParameter{Name=name,Label=label,BeamPartId=beam.PartId,BeamDimension=dimension,Group="Пояс"});
            void Bind(PartInstance part,string property,string formula)
                =>mark.Bindings.Add(new PartBinding{PartId=part.PartId,Property=property,Formula=formula});
            void Place(PartInstance part,string x,string y,string z,string rx="0",string rz="0",Guid parent=default)
                =>mark.PlacementRules.Add(new PlacementRule{Kind=PlacementRuleKind.OffsetFromPart,TargetInstanceId=part.Id,
                    ReferenceInstanceId=parent,ExprX=x,ExprY=y,ExprZ=z,ExprRotXDeg=rx,ExprRotZDeg=rz});

            Input("L_beam","Длина участка пояса",planOblique?Math.Max(2400,plateLength+150):2400,"Пояс");
            Input("D","Диаметр "+member,diameter,"Труба");
            Input("Beta","Наклон трубы по высоте",angle,"Труба","град");
            Input("L_pipe","Длина участка "+member,planOblique?2000:1500,"Труба");
            if(planOblique)
            {
                Input("Alpha","Угол трубы к поясу в плане",oblique.Angle,"Труба","град");
                Input("Rib_pitch","Шаг поперечных рёбер",oblique.RibPitch,"Рёбра");
                Input("Wall_D","Диаметр трубы ограждения",630,"Ограждение");
                Input("Wall_pitch","Шаг труб ограждения",1000,"Ограждение");
                Input("Wall_clearance","Просвет от пояса до трубы",100,"Ограждение");
                Input("Shelf_width","Ширина выреза по трубе ограждения",450,"Ограждение");
                Input("Shelf_t","Толщина опорного листа ограждения",12,"Ограждение");
            }
            Input("L_plate","Длина опорного листа",plateLength,"Опорный лист");
            Input("H_plate","Высота опорного листа",plateHeight,"Опорный лист");
            Input("T_plate","Толщина опорного листа",plateThickness,"Опорный лист");
            Input("T_rib","Толщина рёбер",ribThickness,"Рёбра");
            Input("H_rib","Высота ребра у опорного листа",ribHeight,"Рёбра");
            Input("Heel","Высота ребра у свободной кромки",heelHeight,"Рёбра");
            Input("Gusset_step","Расстояние между уровнями косынок",planOblique?oblique.LevelSpacing:diameter/6d,"Косынки");
            Formula("Pipe_stock","Запас до плоскости торца",planOblique?
                "D / 2 * sqrt(cos(Alpha)^2 + (sin(Alpha) * sin(Beta))^2) + 25":
                "D / 2 * abs(sin(Beta)) + 25","Труба");

            var widths=sections.Select((_,i)=>"B"+(i+1)).ToList();
            Formula("Pack_width","Высота пакета",string.Join(" + ",widths),"Пояс");
            var beams=new List<(PartInstance Instance,string Center)>();
            for(int i=0;i<sections.Count;i++)
            {
                string row=(i+1).ToString();
                var beam=mark.AddPart(new PartDefinition{Name="Двутавр пояса, ряд "+row,Kind=PartKind.IBeam,
                    Material="С255",IBeam=sections[i]},new RigidPlacement());
                Measure(beam,"H"+row,"Height","Высота профиля ряда "+row);
                Measure(beam,"B"+row,"Width","Ширина полки ряда "+row);
                Measure(beam,"S"+row,"WebThickness","Толщина стенки ряда "+row);
                Bind(beam,"IBeam.Length",planOblique?"max(L_beam, Face_length)":"L_beam");
                string center="-Pack_width / 2 + B"+row+" / 2";
                if(i>0)center+=" + "+string.Join(" + ",widths.Take(i));
                Place(beam,planOblique?"-max(L_beam, Face_length) / 2":"-L_beam / 2","-H"+row+" / 2",center,"0","0");
                // A quarter turn about world Y maps local X to -Z and
                // local Z to +X. The webs are horizontal, with front flanges at Y=0.
                mark.PlacementRules.Last().ExprRotYDeg="90";
                beams.Add((beam,center));
            }
            if(planOblique)
            {
                string deepest=Enumerable.Range(1,sections.Count).Select(i=>"H"+i).Aggregate((a,b)=>"max("+a+", "+b+")");
                Formula("Pack_depth","Глубина пакета",deepest,"Пояс");
                var pile=mark.AddPart(new PartDefinition{Name="Труба ограждения",Material="С245",Kind=PartKind.Pipe,
                    Pipe=new PipeShape{OuterDiameter=630,Thickness=10,Length=3000}},new RigidPlacement());
                Bind(pile,"Pipe.OuterDiameter","Wall_D");
                foreach(int column in new[]{0,-1,1})
                {
                    var wall=column==0?pile:mark.CopyInstance(pile.Id);
                    string x=Number(column)+" * Wall_pitch";
                    Place(wall,x,"-Pack_depth - Wall_clearance - Wall_D / 2","-Pack_width / 2 - 900");
                    foreach(var row in beams)
                    {
                        var shelf=mark.AddPart(new PartDefinition{Name="Опорный лист пояса у трубы ограждения",
                            Material="С245",Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape
                            {
                                Thickness=12,Outer=new List<Point2>{new Point2(-120,-225),new Point2(0,-225),
                                    new Point2(0,225),new Point2(-120,225)}
                            }},new RigidPlacement());
                        Bind(shelf,"PolygonPlate.Thickness","Shelf_t");
                        Place(shelf,x,"0",row.Center+" - Shelf_t / 2","0","90");
                        mark.PlateFits.Add(new PlateFitRule{TargetInstanceId=shelf.Id,LeftInstanceId=wall.Id,
                            LeftFace=PlateFace.PipeOutside,RightInstanceId=row.Instance.Id,RightFace=PlateFace.BeamLowerOuter,
                            Bottom="-Shelf_width / 2",Top="Shelf_width / 2"});
                    }
                }
                Bind(pile,"Pipe.Length","Pack_width + 1800");
            }

            var front=mark.AddPart(new PartDefinition{Name="Опорный лист",Position=platePosition.ToString(),
                Material="С245",IncludeInSpec=true,Kind=PartKind.RectangularPlate,
                Plate=new RectangularPlateShape{Length=plateLength,Width=plateHeight,Thickness=plateThickness}},new RigidPlacement());
            // Grow the plate when a custom beam stack exceeds the reference envelope.
            string plateSpan="L_plate";
            if(planOblique)
            {
                Formula("Face_length","Длина листа с учётом косого торца",
                    "max(L_plate, max(D / sin(Alpha) + 60, "+Number(oblique.Stations-1)+" * Rib_pitch + T_rib))","Опорный лист");
                plateSpan="Face_length";
            }
            Formula("Face_height","Высота листа с учётом пакета",planOblique?
                "max(H_plate, max(Pack_width + max(0, 2 * H_rib - min(B1, B"+sections.Count+")), D * sqrt(1 + (tan(Beta) / sin(Alpha))^2)))":
                "max(H_plate, max(Pack_width, D / cos(Beta)))","Опорный лист");
            Bind(front,"Plate.Length",plateSpan);Bind(front,"Plate.Width","Face_height");Bind(front,"Plate.Thickness","T_plate");
            Place(front,"-"+plateSpan+" / 2","0","Face_height / 2","-90");

            var tube=mark.AddPart(new PartDefinition{Name="Труба "+member,Material="С245",Kind=PartKind.Pipe,
                Pipe=new PipeShape{OuterDiameter=diameter,Thickness=8,Length=1500}},new RigidPlacement());
            Bind(tube,"Pipe.OuterDiameter","D");Bind(tube,"Pipe.Length","L_pipe");
            Place(tube,planOblique?"-Pipe_stock / tan(Alpha)":"0","T_plate - Pipe_stock",
                planOblique?"Pipe_stock * tan(Beta) / sin(Alpha)":"Pipe_stock * tan(Beta)","-(90 + Beta)",
                planOblique?"Alpha - 90":"0");
            mark.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=tube.Id,PlateInstanceId=front.Id,
                Start=true,Face=PlateFace.Top});

            var plan=new FamilyViewTemplate{Name="План узла",Hidden=true,OffsetX=3000};
            var elevation=new FamilyViewTemplate{Name="Вид со стороны "+member,Hidden=true,OffsetX=6000,
                Frame=new RigidPlacement{AxisX=new Vector3(-1,0,0),AxisY=new Vector3(0,0,1)}};
            var section=new FamilyViewTemplate{Name="Разрез 1-1",IsSection=true,FullCut=true,OffsetX=3000,OffsetY=-2400,
                Frame=new RigidPlacement{Origin=new Vector3(planOblique?0:150,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)}};
            ViewAnchor End(int sign)=>new ViewAnchor{Kind=ViewAnchorKind.PartExtremum,InstanceId=front.Id,Axis=0,Sign=sign};
            plan.Dimensions.Add(new ViewDimension{Kind=ViewDimensionKind.Horizontal,AnchorA=End(-1),AnchorB=End(1),OffsetY=-120});

            var weld=new WeldDefinition{LegMm=10,Style=ViewWeldStyle.Factory};
            mark.WeldDefinitions.Add(weld);
            void AddWeld(PartInstance support,string key)
            {
                var rule=new WeldConnectionRule{SourcePrimaryId=tube.Id,SourceSecondaryId=support.Id,
                    FixedSecondaryId=support.Id,DefinitionId=weld.Id,PrimaryScope=new AnnotationScope{InstanceId=tube.Id},
                    ModelPath=new ModelWeldPath{Top=true,FaceKey=key}};
                mark.WeldConnectionRules.Add(rule);
                foreach(var view in new[]{plan,elevation,section})
                    view.AnnotationRules.Add(new AnnotationRule{Schema=2,OwnerViewId=view.Id,SourceInstanceId=tube.Id,
                        ConnectionRuleId=rule.Id,Scope=Json.Copy(rule.PrimaryScope),Template=new AnnotationTemplate
                        {
                            Weld=new ViewWeldOverlay{InstanceId=tube.Id,SourceKey=ModelWelds.Source(rule.Id),DefinitionId=weld.Id}
                        }});
            }
            AddWeld(front,ModelWelds.PipeEndFaceKey(true,false));

            // Identical gussets share the workpiece definition. Their local planes
            // follow the pipe, with one generator on each side of every gusset.
            PartInstance commonGusset=null;
            foreach(int sign in new[]{-1,1})
            {
                PartInstance firstGusset=planOblique?null:commonGusset;
                double across=planOblique?(sign<0?oblique.LongAcross:oblique.ShortAcross):350;
                double axial=planOblique?(sign<0?oblique.LongAlong:oblique.ShortAlong):350;
                double thickness=planOblique?oblique.GussetThickness:8;
                double half=thickness/2;
                string position=planOblique?(sign<0?oblique.LongPosition:oblique.ShortPosition).ToString():"5";
                foreach(int level in new[]{-1,0,1})
                {
                    var gusset=firstGusset==null?mark.AddPart(new PartDefinition{Name="Косынка "+member,Position=position,
                        Material="С245",IncludeInSpec=true,Kind=PartKind.PolygonPlate,PolygonPlate=new PolygonPlateShape
                        {
                            Thickness=thickness,MassBasis=PlateMassBasis.ExplicitRectangle,BlankLength=across,BlankWidth=axial,
                            Outer=new List<Point2>{new Point2(0,0),new Point2(across,0),new Point2(0,axial)}
                        }},new RigidPlacement()):mark.CopyInstance(firstGusset.Id);
                    if(firstGusset==null&&planOblique)
                    {
                        string slope=Number(sign)+" * cos(Alpha) / (sin(Alpha) * cos(Beta))";
                        string run="min("+Number(across)+", min("+Number(axial*.7)+" / max(1, abs("+slope+")), "+
                            "Face_length / 2 * sin(Alpha) - D / 2 - 5))";
                        string rise="min("+Number(axial*.6)+", "+Number(axial)+" + min(0, ("+slope+") * ("+run+")))";
                        mark.PolygonBindings.Add(new PolygonBinding{PartId=gusset.PartId,Outer=new List<VertexExpr>
                        {
                            new VertexExpr{ExprX="0",ExprY="0"}, new VertexExpr{ExprX=run,ExprY="("+slope+") * ("+run+")"},
                            new VertexExpr{ExprX="0",ExprY=rise}
                        }});
                    }
                    firstGusset=firstGusset??gusset;
                    string tier=level==0?"0":Number(level)+" * Gusset_step";
                    string radial=Number(sign)+" * (sqrt((D / 2)^2 - (abs("+tier+") + "+Number(half)+")^2) - 0.01)";
                    string axialStation=planOblique?
                        "(Pipe_stock + cos(Alpha) * ("+radial+") + sin(Alpha) * sin(Beta) * ("+tier+")) / (sin(Alpha) * cos(Beta))":
                        "(Pipe_stock + sin(Beta) * ("+tier+")) / cos(Beta)";
                    Place(gusset,radial,tier+" + "+Number(sign*half),axialStation,"90",sign<0?"180":"0",tube.Id);
                    AddWeld(gusset,ModelWelds.NegativePipeFlank);
                }
                if(!planOblique)commonGusset=firstGusset;
            }

            // Each side follows its own outer web. Keep separate definitions
            // when their depths differ. Use the same stations above and below.
            foreach(int side in new[]{-1,1})
            {
                string row=(side<0?1:sections.Count).ToString();
                string span="H"+row+(reference==5||reference==10?" - 12":" - 13");
                var shape=new PolygonPlateShape{Thickness=ribThickness,MassBasis=PlateMassBasis.ExplicitRectangle,
                    BlankLength=530,BlankWidth=ribHeight,Outer=new List<Point2>{new Point2(0,0),new Point2(530,0),
                        new Point2(530,ribHeight),new Point2(0,heelHeight)},
                    Corners=new List<PlateCorner>{new PlateCorner{VertexIndex=0,Kind=PlateCornerKind.Chamfer,Size=25},
                        new PlateCorner{VertexIndex=1,Kind=PlateCornerKind.Chamfer,Size=25}}};
                var first=mark.AddPart(new PartDefinition{Name=side<0?"Ребро пояса, нижнее":"Ребро пояса, верхнее",
                    Position=(side<0?ribPosition:100+ribPosition).ToString(),Material="С245",IncludeInSpec=true,
                    Kind=PartKind.PolygonPlate,PolygonPlate=shape},new RigidPlacement());
                Bind(first,"PolygonPlate.Thickness","T_rib");
                Bind(first,"PolygonPlate.BlankLength",span);Bind(first,"PolygonPlate.BlankWidth","H_rib");
                mark.PolygonBindings.Add(new PolygonBinding{PartId=first.PartId,Outer=new List<VertexExpr>
                {
                    new VertexExpr{ExprX="0",ExprY="0"}, new VertexExpr{ExprX=span,ExprY="0"},
                    new VertexExpr{ExprX=span,ExprY="H_rib"}, new VertexExpr{ExprX="0",ExprY="Heel"}
                }});
                int i=0;
                var stations=planOblique?Enumerable.Range(0,oblique.Stations).Select(j=>Number(j-(oblique.Stations-1)/2.0)+" * Rib_pitch"):
                    new[]{"-600","-150","150","600"};
                foreach(string station in stations)
                {
                    var rib=i++==0?first:mark.CopyInstance(first.Id);
                    Place(rib,station+" - "+Number(side)+" * T_rib / 2","-("+span+")",
                        Number(side)+" * (Pack_width / 2 - ("+(planOblique?"B"+row:"B"+row+" - S"+row)+") / 2)",Number(side*90),"90");
                }
            }

            ParametricEngine.Solve(mark);
            return new NodeFamilyTemplate{Schema=5,BraceReference=reference,Mark=mark,Name=mark.Name,
                Category="Узловые примыкания (3D)",
                Description="Узел "+reference+" по РД. Профили перечисляются снизу вверх. Размеры заготовок взяты из спецификации. "+
                    (planOblique?"Трубы ограждения и опорные листы заданы редактируемыми параметрами.":"Наклон и уровни косынок редактируются."),
                Views=new List<FamilyViewTemplate>{plan,elevation,section}};
        }
    }
}
