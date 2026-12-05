using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public static partial class NodeFamilyLibrary
    {
        public static NodeFamilyTemplate CreateReferenceBrace(int reference,IEnumerable<string> profiles=null)
        {
            switch(reference)
            {
                case 4: return BuildReferenceBrace(4,profiles??Enumerable.Repeat("55Б1",2),720,1630,830,16,300,105,12,20,6,7);
                case 5: return BuildReferenceBrace(5,profiles??Enumerable.Repeat("50Б1",3),720,1630,810,12,180,100,8,15,8,9);
                case 6: return BuildReferenceBrace(6,profiles??Enumerable.Repeat("55Б1",3),820,1740,935,12,240,105,14,15,10,11);
                default: throw new ArgumentOutOfRangeException(nameof(reference));
            }
        }

        static NodeFamilyTemplate BuildReferenceBrace(int reference,IEnumerable<string> profiles,int diameter,
            int plateLength,int plateHeight,int plateThickness,int ribHeight,int heelHeight,int ribThickness,
            int angle,int platePosition,int ribPosition)
        {
            var sections=profiles.Select(profile=>BeamCatalog.Create(profile,2400)).ToList();
            Guard.Require(sections.Count>0,"Укажите хотя бы один профиль пояса.");
            var mark=new AssemblyMark{Schema=51,Code="РД-"+reference,Name="Подкос к распределительному поясу, узел "+reference};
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

            Input("L_beam","Длина участка пояса",2400,"Пояс");
            Input("D","Диаметр подкоса",diameter,"Подкос");
            Input("Beta","Наклон подкоса",angle,"Подкос","град");
            Input("L_pipe","Длина участка подкоса",1500,"Подкос");
            Input("L_plate","Длина опорного листа",plateLength,"Опорный лист");
            Input("H_plate","Высота опорного листа",plateHeight,"Опорный лист");
            Input("T_plate","Толщина опорного листа",plateThickness,"Опорный лист");
            Input("T_rib","Толщина рёбер",ribThickness,"Рёбра");
            Input("H_rib","Высота ребра у опорного листа",ribHeight,"Рёбра");
            Input("Heel","Высота ребра у свободной кромки",heelHeight,"Рёбра");
            Input("Gusset_step","Расстояние между уровнями косынок",diameter/6d,"Косынки");
            Formula("Pipe_stock","Запас до плоскости торца","D / 2 * abs(sin(Beta)) + 25","Подкос");

            var widths=sections.Select((_,i)=>"B"+(i+1)).ToList();
            Formula("Pack_width","Высота пакета",string.Join(" + ",widths),"Пояс");
            for(int i=0;i<sections.Count;i++)
            {
                string row=(i+1).ToString();
                var beam=mark.AddPart(new PartDefinition{Name="Двутавр пояса, ряд "+row,Kind=PartKind.IBeam,
                    Material="С255",IBeam=sections[i]},new RigidPlacement());
                Measure(beam,"H"+row,"Height","Высота профиля ряда "+row);
                Measure(beam,"B"+row,"Width","Ширина полки ряда "+row);
                Measure(beam,"S"+row,"WebThickness","Толщина стенки ряда "+row);
                Bind(beam,"IBeam.Length","L_beam");
                string center="-Pack_width / 2 + B"+row+" / 2";
                if(i>0)center+=" + "+string.Join(" + ",widths.Take(i));
                Place(beam,"-L_beam / 2","-H"+row+" / 2",center,"0","0");
                // A quarter turn about world Y maps local X to -Z and
                // local Z to +X. The webs are horizontal, with front flanges at Y=0.
                mark.PlacementRules.Last().ExprRotYDeg="90";
            }

            var front=mark.AddPart(new PartDefinition{Name="Опорный лист",Position=platePosition.ToString(),
                Material="С245",IncludeInSpec=true,Kind=PartKind.RectangularPlate,
                Plate=new RectangularPlateShape{Length=plateLength,Width=plateHeight,Thickness=plateThickness}},new RigidPlacement());
            // Grow the plate when a custom beam stack exceeds the reference envelope.
            Formula("Face_height","Высота листа с учётом пакета","max(H_plate, max(Pack_width, D / cos(Beta)))","Опорный лист");
            Bind(front,"Plate.Length","L_plate");Bind(front,"Plate.Width","Face_height");Bind(front,"Plate.Thickness","T_plate");
            Place(front,"-L_plate / 2","0","Face_height / 2","-90");

            var tube=mark.AddPart(new PartDefinition{Name="Труба подкоса",Material="С245",Kind=PartKind.Pipe,
                Pipe=new PipeShape{OuterDiameter=diameter,Thickness=8,Length=1500}},new RigidPlacement());
            Bind(tube,"Pipe.OuterDiameter","D");Bind(tube,"Pipe.Length","L_pipe");
            Place(tube,"0","T_plate - Pipe_stock","Pipe_stock * tan(Beta)","-(90 + Beta)");
            mark.EndPlaneLinks.Add(new EndPlaneLink{MemberInstanceId=tube.Id,PlateInstanceId=front.Id,
                Start=true,Face=PlateFace.Top});

            var plan=new FamilyViewTemplate{Name="План узла",Hidden=true,OffsetX=3000};
            var elevation=new FamilyViewTemplate{Name="Вид со стороны подкоса",Hidden=true,OffsetX=6000,
                Frame=new RigidPlacement{AxisX=new Vector3(-1,0,0),AxisY=new Vector3(0,0,1)}};
            var section=new FamilyViewTemplate{Name="Разрез 1-1",IsSection=true,FullCut=true,OffsetX=3000,OffsetY=-2400,
                Frame=new RigidPlacement{Origin=new Vector3(150,0,0),AxisX=new Vector3(0,1,0),AxisY=new Vector3(0,0,1)}};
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
            var gussetShape=new PolygonPlateShape{Thickness=8,MassBasis=PlateMassBasis.ExplicitRectangle,
                BlankLength=350,BlankWidth=350,Outer=new List<Point2>{new Point2(0,0),new Point2(350,0),new Point2(0,350)}};
            PartInstance firstGusset=null;
            foreach(int sign in new[]{-1,1})
            foreach(int level in new[]{-1,0,1})
            {
                var gusset=firstGusset==null?mark.AddPart(new PartDefinition{Name="Косынка подкоса",Position="5",
                    Material="С245",IncludeInSpec=true,Kind=PartKind.PolygonPlate,PolygonPlate=gussetShape},new RigidPlacement()):
                    mark.CopyInstance(firstGusset.Id);
                firstGusset=firstGusset??gusset;
                string tier=level==0?"0":Number(level)+" * Gusset_step";
                string radial="sqrt((D / 2)^2 - (abs("+tier+") + 4)^2) - 0.01";
                Place(gusset,Number(sign)+" * ("+radial+")",tier+" + "+Number(sign*4),
                    "(Pipe_stock + sin(Beta) * ("+tier+")) / cos(Beta)", "90",sign<0?"180":"0",tube.Id);
                AddWeld(gusset,ModelWelds.NegativePipeFlank);
            }

            // Each side follows its own outer web. Keep separate definitions
            // when their depths differ, and reserve the same eight locations.
            foreach(int side in new[]{-1,1})
            {
                string row=(side<0?1:sections.Count).ToString();
                string span="H"+row+(reference==5?" - 12":" - 13");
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
                foreach(int station in new[]{-600,-150,150,600})
                {
                    var rib=i++==0?first:mark.CopyInstance(first.Id);
                    Place(rib,Number(station)+" - "+Number(side)+" * T_rib / 2","-("+span+")",
                        Number(side)+" * (Pack_width / 2 - (B"+row+" - S"+row+") / 2)",Number(side*90),"90");
                }
            }

            ParametricEngine.Solve(mark);
            return new NodeFamilyTemplate{Schema=5,BraceReference=reference,Mark=mark,Name=mark.Name,
                Category="Узловые примыкания (3D)",
                Description="Узел "+reference+" по РД. Профили перечисляются снизу вверх. Размеры заготовок взяты из спецификации; наклон и уровни косынок редактируются.",
                Views=new List<FamilyViewTemplate>{plan,elevation,section}};
        }
    }
}
