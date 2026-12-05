using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace KotNode.Core
{
    // Versioned, CAD-independent draft model. Not yet embedded in schema-1 Project.
    public sealed class AssemblyMark
    {
        public int Schema { get; set; } = 1;
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Code { get; set; } = "У-01";
        public string Name { get; set; } = "Произвольный узел";
        public Vector3 LayoutOrigin { get; set; }
        public double? AnnotationScale { get; set; }
        public double? WeldSectionMinimumPaperMm { get; set; }
        public List<PartDefinition> Parts { get; set; } = new List<PartDefinition>();
        public List<PartInstance> Instances { get; set; } = new List<PartInstance>();
        public List<WeldDefinition> WeldDefinitions { get; set; }=new List<WeldDefinition>();
        public List<WeldConnectionRule> WeldConnectionRules { get; set; }=new List<WeldConnectionRule>();
        public List<MarkParameter> Parameters { get; set; } = new List<MarkParameter>();
        public List<PartBinding> Bindings { get; set; } = new List<PartBinding>();
        public List<RebarPathBinding> RebarBindings { get; set; } = new List<RebarPathBinding>();
        public List<PolygonBinding> PolygonBindings { get; set; } = new List<PolygonBinding>();
        public List<PlateFitRule> PlateFits { get; set; } = new List<PlateFitRule>();
        public WalerSplice WalerSplice { get; set; }
        public WalerCorner WalerCorner { get; set; }
        public List<EndPlaneLink> EndPlaneLinks { get; set; } = new List<EndPlaneLink>();
        public List<PlacementRule> PlacementRules { get; set; } = new List<PlacementRule>();

        public void Validate()
        {
            Guard.Require(!AnnotationScale.HasValue||(Schema>=22&&Guard.Finite(AnnotationScale.Value)&&AnnotationScale.Value>0&&AnnotationScale.Value<=1000),"Масштаб узла должен быть от 0 до 1000 и требует версии модели 22.");
            Guard.Require(!WeldSectionMinimumPaperMm.HasValue||(Schema>=25&&Guard.Finite(WeldSectionMinimumPaperMm.Value)&&WeldSectionMinimumPaperMm.Value>=0&&WeldSectionMinimumPaperMm.Value<=20),"Минимальный катет изображения должен быть от 0 до 20 мм на бумаге и требует версии модели 25.");
            // Schema 5 is reserved for the multi-node legacy-reader sentinel.
            Guard.Require((Schema == 1 || Schema == 2 || Schema == 3 || Schema == 4 || Schema == 6 || Schema == 7 || Schema == 8 || Schema == 9 || Schema == 10 || Schema == 11 || Schema == 12 || Schema == 13 || Schema == 14 || Schema == 15 || Schema == 16 || Schema == 17 || Schema == 18 || Schema == 19 || Schema == 20 || Schema == 21 || Schema == 22 || Schema == 23 || Schema == 24 || Schema == 25 || Schema == 26 || Schema == 27 || Schema == 28 || Schema == 29 || Schema == 30 || Schema == 31 || Schema == 32 || Schema == 33 || Schema == 34 || Schema == 35 || Schema == 36 || Schema == 37 || Schema == 38 || Schema == 39 || Schema == 40 || Schema == 41 || Schema == 42 || Schema == 43 || Schema == 44 || Schema == 45 || Schema == 46 || Schema == 47 || Schema == 48 || Schema == 49 || Schema == 50 || Schema == 51 || Schema == 52 || Schema == 53) && Id != Guid.Empty && Guard.Text(Code) && Guard.Text(Name), "Неверная марка или версия модели.");
            Guard.Require(Parts != null && Instances != null, "Отсутствует состав марки.");
            Guard.Require(LayoutOrigin==null||(Schema>=4&&LayoutOrigin.IsFinite()&&Math.Abs(LayoutOrigin.Z)<1e-8),"Размещение узла требует версии модели 4 и мировой XY.");
            Guard.Require(Schema>=2||WeldDefinitions==null||WeldDefinitions.Count==0,"Определения швов требуют версии модели 2.");
            var weldIds=new HashSet<Guid>();
            foreach(var definition in WeldDefinitions??new List<WeldDefinition>())
            {Guard.Require(definition!=null,"Пустое определение шва.");definition.Validate();Guard.Require(Schema>=27||!definition.UseSharedSectionDisplay,"Общий режим изображения шва требует версии модели 27.");Guard.Require(weldIds.Add(definition.Id),"Дубли определений швов.");}
            WeldConnections.Validate(this);
            var ids = new HashSet<Guid>();
            var positions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Parts)
            {
                Guard.Require(p != null, "Пустая деталь.");
                Guard.Require(Schema>=3||!MemberEndCuts.HasCuts(p),"Подрезки требуют версии модели 3.");
                p.Validate();
                Guard.Require(Schema>=52||!p.UpperHalfBeam,"Столик требует модели версии 52.");
                Guard.Require(p.Kind!=PartKind.IBeam||p.IBeam.FlangeSlope==0||Schema>=36,"Наклонные полки требуют модели версии 36.");
                Guard.Require(Schema>=46||!Guard.Text(p.SpecificationSection),"Раздел детали в спецификации требует модели версии 46.");
                Guard.Require(Schema>=(p.PolygonPlate?.PipeEdge?.MinimumSchema??1),"Цилиндрическая подгонка требует более новой версии модели.");
                Guard.Require(Schema>=39||!p.HasPlatePipeEdge,"Дуговая кромка под трубу требует модели версии 39.");
                Guard.Require(Schema>=38||!p.HasMovingPlateCorners,"Обработка скошенных углов требует модели версии 38.");
                Guard.Require(Schema>=37||!p.HasPlateSideBevel,"Скос листа требует модели версии 37.");
                Guard.Require(Schema>=12||!BeamFlangeNotches.HasCuts(p),"Местные вырезы двутавров требуют версии модели 12.");
                Guard.Require(Schema>=43||!BeamFlangeNotches.HasOpenEnd(p),"Вырезы, открытые к торцу двутавра, требуют версии модели 43.");
                Guard.Require(Schema>=11||!PlateCorners.HasFillets(p),"Скругления листа требуют версии модели 11.");
                Guard.Require(Schema>=10||!PlateCorners.HasCuts(p),"Обработка углов листа требует версии модели 10.");
                Guard.Require(Schema>=6||!p.UsesPlateBlank,"Учёт листовой заготовки требует версии модели 6.");
                Guard.Require(ids.Add(p.Id), "Дубли идентификаторов деталей.");
                if (p.IncludeInSpec) Guard.Require(positions.Add(p.Position.Trim()), "Дубли позиций спецификации.");
            }
            Guard.Require(Schema>=52||!(Bindings?.Any(b=>b?.Property=="PolygonPlate.SideBevel.LeftShift")??false),
                "Формула скоса листа требует модели версии 52.");
            foreach(var parameter in (Parameters??new List<MarkParameter>()).Where(p=>p?.BeamPartId!=null))
            {
                Guard.Require(Schema>=51,"Параметры сечения двутавра требуют модели версии 51.");
                ParametricEngine.BeamParameterValue(this,parameter);
            }
            var instanceIds = new HashSet<Guid>();
            foreach (var i in Instances)
            {
                Guard.Require(i != null && i.Id != Guid.Empty && instanceIds.Add(i.Id), "Неверный или повторный экземпляр.");
                Guard.Require(ids.Contains(i.PartId), "Экземпляр ссылается на отсутствующую деталь.");
                Guard.Require(Schema>=53||!i.Inactive,"Временное исключение детали по условиям стыка требует модели версии 53.");
                Guard.Require(i.Placement != null, "Отсутствует положение детали.");
                i.Placement.Validate();
            }
            Guard.Require(Schema>=7||EndPlaneLinks==null||EndPlaneLinks.Count==0,"Связи торцов требуют версии модели 7.");
            Guard.Require(Schema>=8||!KotNode.Core.EndPlaneLinks.HasBeamSupport(this),"Связи с двутавром требуют версии модели 8.");
            KotNode.Core.EndPlaneLinks.Validate(this);
            Guard.Require(Schema>=9||!SupportFacePlacement.HasRules(this),"Размещение по опорной поверхности требует версии модели 9.");
            SupportFacePlacement.Validate(this);
            KotNode.Core.PlateFits.Validate(this);
            WalerSplice?.Validate(this);
            WalerCorner?.Validate(this);
            ArrayExclusions.Validate(this);
            PlacementArrays.ValidateDormant(this);
            Guard.Require(Schema>=13||!RebarPathFormulas.HasBindings(this),"Формулы оси стержня требуют версии модели 13 (Knot 0.3.10).");
            RebarPathFormulas.Validate(this);
            Guard.Require(Schema>=14||!(PlacementRules??new List<PlacementRule>()).Any(r=>r.Kind==PlacementRuleKind.RectangularArray),"Прямоугольные массивы требуют версии модели 14 (Knot 0.3.11).");
        }

        public List<AssemblySpecRow> Specification()
        {
            Validate();
            var counts = Instances.Where(i=>ArrayExclusions.IsActive(this,i.Id)).GroupBy(i => i.PartId).ToDictionary(g => g.Key, g => g.Count());
            var rows = new List<AssemblySpecRow>();
            foreach (var p in Parts.Where(p => p.IncludeInSpec && counts.ContainsKey(p.Id)))
            {
                double mass = p.UnitMassKg();
                double total = mass * counts[p.Id];
                Guard.Require(Guard.Finite(total), "Переполнение массы.");
                rows.Add(new AssemblySpecRow { PartId = p.Id, Position = p.Position, Name = p.Name, Kind = p.Kind,
                    Material = p.Material, Count = counts[p.Id], UnitMassKg = mass, TotalMassKg = total });
            }
            return rows;
        }

        // Commands validate before mutation; failed edits leave the mark unchanged.
        public PartInstance AddPart(PartDefinition definition, RigidPlacement placement)
        {
            Validate();
            Guard.Require(definition != null && placement != null, "Не задана деталь или положение.");
            var part = Json.Copy(definition);
            var instance = new PartInstance { PartId = part.Id, Placement = Json.Copy(placement) };
            var draft = Json.Copy(this);
            draft.Parts.Add(part);
            draft.Instances.Add(instance);
            if(part.Kind==PartKind.IBeam&&part.IBeam.FlangeSlope!=0)draft.Schema=Math.Max(draft.Schema,36);
            if(part.UpperHalfBeam)draft.Schema=Math.Max(draft.Schema,52);
            if(Guard.Text(part.SpecificationSection))draft.Schema=Math.Max(draft.Schema,46);
            if(part.HasPlatePipeEdge)draft.Schema=Math.Max(draft.Schema,part.PolygonPlate.PipeEdge.MinimumSchema);
            if(part.HasMovingPlateCorners)draft.Schema=Math.Max(draft.Schema,38);
            if(part.HasPlateSideBevel)draft.Schema=Math.Max(draft.Schema,37);
            if(part.UsesPlateBlank)draft.Schema=Math.Max(draft.Schema,6);
            if(PlateCorners.HasCuts(part))draft.Schema=Math.Max(draft.Schema,10);
            if(PlateCorners.HasFillets(part))draft.Schema=Math.Max(draft.Schema,11);
            if(BeamFlangeNotches.HasCuts(part))draft.Schema=Math.Max(draft.Schema,12);
            if(BeamFlangeNotches.HasOpenEnd(part))draft.Schema=Math.Max(draft.Schema,43);
            draft.Validate();
            Schema=draft.Schema;
            Parts.Add(part);
            Instances.Add(instance);
            return instance;
        }

        public void SetPlacement(Guid instanceId, RigidPlacement placement)
        {
            Validate();
            var instance = FindInstance(instanceId);
            Guard.Require(placement != null, "Не задано положение.");
            placement.Validate();
            instance.Placement = Json.Copy(placement);
        }

        public void ReplaceDefinition(Guid partId, PartDefinition replacement)
        {
            Validate();
            Guard.Require(replacement != null && replacement.Id == partId, "Нельзя менять идентификатор детали.");
            int index = Parts.FindIndex(p => p.Id == partId);
            Guard.Require(index >= 0, "Деталь не найдена.");
            var copy = Json.Copy(replacement);
            var draft = Json.Copy(this);
            draft.Parts[index] = copy;
            Guid? mirrored=copy.Kind==PartKind.IBeam?(draft.WalerSplice?.MirrorProfileEdit(draft,copy.Id,copy.IBeam)??
                draft.WalerCorner?.MirrorProfileEdit(draft,copy.Id,copy.IBeam)):null;
            if(copy.Kind==PartKind.IBeam&&copy.IBeam.FlangeSlope!=0)draft.Schema=Math.Max(draft.Schema,36);
            if(copy.UpperHalfBeam)draft.Schema=Math.Max(draft.Schema,52);
            if(Guard.Text(copy.SpecificationSection))draft.Schema=Math.Max(draft.Schema,46);
            if(copy.HasPlatePipeEdge)draft.Schema=Math.Max(draft.Schema,copy.PolygonPlate.PipeEdge.MinimumSchema);
            if(copy.HasMovingPlateCorners)draft.Schema=Math.Max(draft.Schema,38);
            if(copy.HasPlateSideBevel)draft.Schema=Math.Max(draft.Schema,37);
            if(copy.UsesPlateBlank)draft.Schema=Math.Max(draft.Schema,6);
            if(PlateCorners.HasCuts(copy))draft.Schema=Math.Max(draft.Schema,10);
            if(PlateCorners.HasFillets(copy))draft.Schema=Math.Max(draft.Schema,11);
            if(BeamFlangeNotches.HasCuts(copy))draft.Schema=Math.Max(draft.Schema,12);
            if(BeamFlangeNotches.HasOpenEnd(copy))draft.Schema=Math.Max(draft.Schema,43);
            draft.Validate();
            Schema=draft.Schema;
            Parts[index] = copy;
            if(mirrored.HasValue)
                Parts[Parts.FindIndex(p=>p.Id==mirrored.Value)]=draft.Parts.Single(p=>p.Id==mirrored.Value);
        }

        public bool ControlsWalerPlacement(Guid id)=>WalerSplice?.ControlsPlacement(id)==true||WalerCorner?.ControlsPlacement(id)==true;

        // Detach a single instance; the caller supplies a new position for a specifiable part.
        public PartDefinition DetachInstance(Guid instanceId, string newPosition)
        {
            Validate();
            var instance = FindInstance(instanceId);
            var copy = Json.Copy(Parts.Single(p => p.Id == instance.PartId));
            copy.Id = Guid.NewGuid();
            copy.Position = newPosition ?? "";
            var draft = Json.Copy(this);
            draft.Parts.Add(copy);
            draft.Instances.Single(i => i.Id == instanceId).PartId = copy.Id;
            draft.Validate();
            Parts.Add(copy);
            instance.PartId = copy.Id;
            return copy;
        }

        public void RemoveInstance(Guid instanceId)
        {
            Validate();
            KotNode.Core.EndPlaneLinks.RemoveReferencesTo(this,new[]{instanceId});
            RemovePlacementReferencesTo(new[]{instanceId});
            Instances.Remove(FindInstance(instanceId));
        }

        // Only definitions whose last instance disappeared are removed.
        public int RemoveMissingInstances(IEnumerable<Guid> liveIds)
        {
            Validate();
            if(liveIds==null)throw new ArgumentNullException(nameof(liveIds));
            var live=new HashSet<Guid>(liveIds);
            Guard.Require(live.All(id=>Instances.Any(i=>i.Id==id)), "Неизвестный экземпляр на чертеже.");
            var removed=Instances.Where(i=>!live.Contains(i.Id)).ToList();
            KotNode.Core.EndPlaneLinks.RemoveReferencesTo(this,removed.Select(i=>i.Id));
            RemovePlacementReferencesTo(removed.Select(i=>i.Id));
            var affected=new HashSet<Guid>(removed.Select(i=>i.PartId));
            Instances.RemoveAll(i=>!live.Contains(i.Id));
            Parts.RemoveAll(p=>affected.Contains(p.Id)&&!Instances.Any(i=>i.PartId==p.Id));
            foreach(var parameter in (Parameters??new List<MarkParameter>()).Where(p=>p?.BeamPartId!=null&&!Parts.Any(part=>part.Id==p.BeamPartId)))
            {
                parameter.BeamPartId=null;
                parameter.BeamDimension=null;
            }
            RebarBindings?.RemoveAll(b=>!Parts.Any(p=>p.Id==b.PartId));
            Bindings?.RemoveAll(b=>!Parts.Any(p=>p.Id==b.PartId));
            PolygonBindings?.RemoveAll(b=>!Parts.Any(p=>p.Id==b.PartId));
            return removed.Count;
        }

        public void RemoveUnusedDefinition(Guid partId)
        {
            Validate();
            var part = Parts.SingleOrDefault(p => p.Id == partId);
            Guard.Require(part != null, "Деталь не найдена.");
            Guard.Require(!Instances.Any(i => i.PartId == partId), "Деталь используется в узле.");
            Parts.Remove(part);
            foreach(var parameter in (Parameters??new List<MarkParameter>()).Where(p=>p?.BeamPartId!=null&&!Parts.Any(part=>part.Id==p.BeamPartId)))
            {
                parameter.BeamPartId=null;
                parameter.BeamDimension=null;
            }
            RebarBindings?.RemoveAll(b=>b.PartId==partId);
            Bindings?.RemoveAll(b=>b.PartId==partId);
            PolygonBindings?.RemoveAll(b=>b.PartId==partId);
        }

        void RemovePlacementReferencesTo(IEnumerable<Guid> ids)
        {
            var removed=new HashSet<Guid>(ids);
            KotNode.Core.PlateFits.RemoveReferencesTo(this,removed);
            if(WalerSplice?.ContainsAny(removed)==true)WalerSplice=null;
            if(WalerCorner?.RemoveReferences(removed)==true)WalerCorner=null;
            PlacementRules?.RemoveAll(r=>r!=null&&(removed.Contains(r.TargetInstanceId)||removed.Contains(r.ReferenceInstanceId)));
        }

        private PartInstance FindInstance(Guid id)
        {
            var instance = Instances.SingleOrDefault(i => i.Id == id);
            Guard.Require(instance != null, "Экземпляр не найден.");
            return instance;
        }

        // Batch copies share the same definition but own their placement and UUID.
        public List<PartInstance> CopyInstances(Guid id, IEnumerable<Vector3> origins)
        {
            Validate();
            var source=FindInstance(id);
            KotNode.Core.EndPlaneLinks.RequireCopyable(this,source);
            Guard.Require(!ControlsWalerPlacement(source.Id),
                "Деталь управляется стыком пояса. Для копии пояса вставьте ещё один экземпляр семейства.");
            Guard.Require(!(PlateFits??new List<PlateFitRule>()).Any(r=>r.TargetInstanceId==source.Id),"Для копирования подогнанного ребра сначала снимите NAPLATEFIT → Clear. Копирование всего семейства поддерживается.");
            Guard.Require(origins!=null,"Не заданы точки копирования.");
            var points=origins.Take(501).ToList();
            Guard.Require(points.Count>=1&&points.Count<=500,"Допустимо от 1 до 500 дополнительных экземпляров.");
            var result=new List<PartInstance>();
            foreach(var point in points)
            {
                Guard.Require(point!=null&&point.IsFinite(),"Неверная точка копирования.");
                var copy=Json.Copy(source);
                copy.Id=Guid.NewGuid();
                copy.Placement.Origin=new Vector3(point.X,point.Y,point.Z);
                copy.Placement.Validate();
                result.Add(copy);
            }
            Instances.AddRange(result);
            return result;
        }

        public List<PartInstance> LinearCopies(Guid id,Vector3 step,int count)
        {
            Validate();
            var source=FindInstance(id);
            Guard.Require(count>=1&&count<=500&&step!=null&&step.IsFinite()&&Guard.Finite(step.Dot(step))&&step.Dot(step)>1e-12,"Неверный шаг или число дополнительных экземпляров.");
            var o=source.Placement.Origin;
            return CopyInstances(id,Enumerable.Range(1,count).Select(i=>new Vector3(o.X+i*step.X,o.Y+i*step.Y,o.Z+i*step.Z)));
        }

        public PartInstance CopyInstance(Guid id)
        {
            Validate();
            var source = FindInstance(id);
            KotNode.Core.EndPlaneLinks.RequireCopyable(this,source);
            Guard.Require(!ControlsWalerPlacement(source.Id),
                "Деталь управляется стыком пояса. Для копии пояса вставьте ещё один экземпляр семейства.");
            Guard.Require(!(PlateFits??new List<PlateFitRule>()).Any(r=>r.TargetInstanceId==source.Id),"Для копирования подогнанного ребра сначала снимите NAPLATEFIT → Clear. Копирование всего семейства поддерживается.");
            var copy = Json.Copy(source);
            copy.Id = Guid.NewGuid();
            Instances.Add(copy);
            return copy;
        }
    }

    public enum PartKind { Pipe = 1, RectangularPlate = 2, CurvedPlate = 3, PolygonPlate = 4, IBeam = 5, Rebar = 6 }

    // Explicit tagged union: only the active shape may be present, for safe JSON round trips.
    public sealed class PartDefinition
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Position { get; set; } = "";
        public string Name { get; set; } = "";
        public string Material { get; set; } = "С245";
        public double DensityKgM3 { get; set; } = 7850;
        public string SpecificationSection { get; set; }
        public bool IncludeInSpec { get; set; }
        public PartKind Kind { get; set; }
        public PipeShape Pipe { get; set; }
        public RectangularPlateShape Plate { get; set; }
        public CurvedPlateShape CurvedPlate { get; set; }
        public PolygonPlateShape PolygonPlate { get; set; }
        public IBeamShape IBeam { get; set; }
        public RebarShape Rebar { get; set; }
        public MemberEndTreatment EndCuts { get; set; }
        public bool UpperHalfBeam { get; set; }
        public List<BeamFlangeNotch> FlangeNotches { get; set; }=new List<BeamFlangeNotch>();
        internal bool HasPlatePipeEdge => Kind==PartKind.PolygonPlate&&PolygonPlate?.PipeEdge!=null;
        internal bool HasMovingPlateCorners => HasPlateSideBevel&&PolygonPlate.SideBevel.HasMovingCorners(PolygonPlate);
        public bool HasPlateSideBevel => Kind==PartKind.PolygonPlate&&PolygonPlate?.SideBevel!=null;
        public bool UsesPlateBlank => Kind==PartKind.PolygonPlate && PolygonPlate!=null && PolygonPlate.MassBasis!=PlateMassBasis.NetContour;

        public void Validate()
        {
            Guard.Require(Id != Guid.Empty && Guard.Text(Name) && Guard.Text(Material), "Неверные свойства детали.");
            Guard.Require(!IncludeInSpec || Guard.Text(Position), "Учитываемая деталь должна иметь позицию.");
            Guard.Require(Guard.Positive(DensityKgM3), "Неверная плотность материала.");
            Guard.Require(new object[] { Pipe, Plate, CurvedPlate, PolygonPlate, IBeam, Rebar }.Count(s => s != null) == 1, "Должна быть задана ровно одна геометрия детали.");
            switch (Kind)
            {
                case PartKind.Pipe:
                    Guard.Require(Pipe != null && Plate == null && CurvedPlate == null, "Неверная геометрия трубы."); Pipe.Validate(); break;
                case PartKind.RectangularPlate:
                    Guard.Require(Plate != null && Pipe == null && CurvedPlate == null, "Неверная геометрия листа."); Plate.Validate(); break;
                case PartKind.CurvedPlate:
                    Guard.Require(CurvedPlate != null && Pipe == null && Plate == null, "Неверная геометрия криволинейного листа."); CurvedPlate.Validate(); break;
                case PartKind.PolygonPlate: Guard.Require(PolygonPlate != null, "Не задан контур листа."); PolygonPlate.Validate(); break;
                case PartKind.IBeam: Guard.Require(IBeam != null, "Не задан двутавр."); IBeam.Validate(); break;
                case PartKind.Rebar: Guard.Require(Rebar != null, "Не задан стержень."); Rebar.Validate(); break;
                default: throw new InvalidDataException("Неизвестный тип детали.");
            }
            MemberEndCuts.Validate(this);
            BeamFlangeNotches.Validate(this);
            WalerSeat.Validate(this);
        }
        public double UnitMassKg()
        {
            Validate();
            double volume;
            switch (Kind)
            {
                case PartKind.Pipe: volume = Math.PI * Pipe.Thickness * (Pipe.OuterDiameter - Pipe.Thickness) * Pipe.Length; break;
                case PartKind.RectangularPlate: volume = Plate.Length * Plate.Width * Plate.Thickness; break;
                case PartKind.CurvedPlate: volume = CurvedPlate.AngleRadians * CurvedPlate.Thickness * (CurvedPlate.InnerRadius + CurvedPlate.Thickness / 2) * CurvedPlate.Length; break;
                case PartKind.PolygonPlate: volume = PolygonPlate.AccountingAreaMm2() * PolygonPlate.Thickness; break;
                case PartKind.IBeam:
                    if(IBeam.CatalogMassKgPerM.HasValue) { double nominal=IBeam.CatalogMassKgPerM.Value*IBeam.Length/1000; Guard.Require(Guard.Positive(nominal), "Неверная масса двутавра."); return nominal; }
                    volume = IBeam.AreaMm2() * IBeam.Length; break;
                case PartKind.Rebar: volume = Math.PI * Rebar.Diameter * Rebar.Diameter / 4 * Rebar.CenterlineLengthMm(); break;
                default: throw new InvalidDataException("Неизвестный тип детали.");
            }
            double mass = volume * (DensityKgM3 / 1e9);
            Guard.Require(Guard.Positive(mass), "Неверная масса детали.");
            return mass;
        }
    }

    // Dimensions in mm. Pipe and curved plate axes run along local Z;
    // rectangular plate occupies local [0,L] x [0,W] x [0,t].
    // Curved plate starts at local +X and sweeps counterclockwise about +Z.
    public sealed class PipeShape
    {
        public double OuterDiameter { get; set; }
        public double Thickness { get; set; }
        public double Length { get; set; }
        public void Validate() { Guard.Require(Guard.Positive(OuterDiameter) && Guard.Positive(Thickness) && Guard.Positive(Length) && Thickness < OuterDiameter / 2, "Неверные размеры трубы."); }
    }
    public sealed class RectangularPlateShape
    {
        public double Length { get; set; }
        public double Width { get; set; }
        public double Thickness { get; set; }
        public void Validate() { Guard.Require(Guard.Positive(Length) && Guard.Positive(Width) && Guard.Positive(Thickness), "Неверные размеры листа."); }
    }
    public sealed class CurvedPlateShape
    {
        public double InnerRadius { get; set; }
        public double Thickness { get; set; }
        public double Length { get; set; }
        public double AngleRadians { get; set; }
        public void Validate() { Guard.Require(Guard.Positive(InnerRadius) && Guard.Positive(Thickness) && Guard.Positive(Length) && Guard.Positive(AngleRadians) && AngleRadians <= 2 * Math.PI, "Неверные размеры криволинейного листа."); }
    }
    public sealed class Point2
    {
        public double X { get; set; }
        public double Y { get; set; }
        public Point2() { }
        public Point2(double x, double y) { X = x; Y = y; }
    }

    // Contours in local XY, extruded from Z=0 to Z=Thickness.
    // Rings are implicitly closed; winding is immaterial. Holes must be strictly internal.
    public enum PlateMassBasis { NetContour=0, BoundingRectangle=1, ExplicitRectangle=2 }

    public sealed class PolygonPlateShape
    {
        public double Thickness { get; set; }
        public List<Point2> Outer { get; set; } = new List<Point2>();
        public List<List<Point2>> Holes { get; set; } = new List<List<Point2>>();
        public List<RoundHole> RoundHoles { get; set; } = new List<RoundHole>();
        public List<PlateCorner> Corners { get; set; } = new List<PlateCorner>();
        public PlateSideBevel SideBevel { get; set; }
        public PlatePipeEdge PipeEdge { get; set; }
        public PlateContour Contour() => PlateCorners.Build(this);
        public PlateContour UpperContour() => PipeEdge?.Oblique?.Contour(this,Thickness)??(SideBevel==null?Contour():SideBevel.Upper(this).Contour());
        public PlateContour StockContour() => PipeEdge?.Oblique?.Stock(this)??(SideBevel==null?Contour():SideBevel.Stock(this).Contour());
        // Accounting only: the physical contour and holes are never changed.
        public PlateMassBasis MassBasis { get; set; }
        public double BlankLength { get; set; } // local X, mm
        public double BlankWidth { get; set; } // local Y, mm

        public double StockLengthMm() => MassBasis==PlateMassBasis.ExplicitRectangle?BlankLength:StockXSpan();
        public double StockWidthMm() => MassBasis==PlateMassBasis.ExplicitRectangle?BlankWidth:Outer.Max(p=>p.Y)-Outer.Min(p=>p.Y);

        double StockXSpan()
        {
            if(PipeEdge!=null)
            {
                var contour=StockContour();
                return contour.MaxX-contour.MinX;
            }
            if(SideBevel==null)return Outer.Max(p=>p.X)-Outer.Min(p=>p.X);
            var stock=SideBevel.Stock(this).Outer;
            return stock.Max(p=>p.X)-stock.Min(p=>p.X);
        }

        public void Validate()
        {
            double netArea=NetAreaMm2();
            Guard.Require(Enum.IsDefined(typeof(PlateMassBasis),MassBasis),"Неизвестный способ учёта листа.");
            if(MassBasis==PlateMassBasis.ExplicitRectangle)
            {
                Guard.Require(Guard.Positive(BlankLength)&&Guard.Positive(BlankWidth),"Размеры заготовки должны быть положительными.");
                var contour=StockContour();
                Guard.Require(BlankLength>=contour.MaxX-contour.MinX-PolygonChecks.Eps &&
                    BlankWidth>=contour.MaxY-contour.MinY-PolygonChecks.Eps,
                    "Заготовка меньше контура листа по локальным осям X/Y.");
            }
            Guard.Require(Guard.Positive(MassBasis==PlateMassBasis.NetContour?netArea:StockLengthMm()*StockWidthMm()),"Неверная площадь заготовки.");
        }

        public double AccountingAreaMm2() => MassBasis==PlateMassBasis.NetContour?NetAreaMm2():StockLengthMm()*StockWidthMm();

        // Section area varies linearly through thickness for planar side bevels.
        public double NetAreaMm2()
        {
            var oblique=PipeEdge?.Oblique;
            if(oblique!=null)
            {
                Guard.Require(Guard.Positive(Thickness)&&Holes!=null&&RoundHoles!=null,"Неверные параметры листа.");
                var lowerContour=Contour();
                double lowerArea=FaceNetAreaMm2(lowerContour);
                FaceNetAreaMm2(UpperContour());
                oblique.ValidateHoleClearance(this);
                double area=oblique.MeanArea(this)-(lowerContour.AreaMm2-lowerArea);
                Guard.Require(Guard.Positive(area),"Неверная площадь листа.");
                return area;
            }
            SideBevel?.Validate(this);
            double lower=FaceNetAreaMm2();
            return SideBevel==null?lower:(lower+SideBevel.Upper(this).FaceNetAreaMm2())/2;
        }

        double FaceNetAreaMm2(PlateContour contour=null)
        {
            Guard.Require(Guard.Positive(Thickness) && Holes != null && RoundHoles != null, "Неверные параметры листа.");
            contour=contour??Contour();var outer=contour.Points;
            double area = contour.AreaMm2;
            for (int i = 0; i < Holes.Count; i++)
            {
                var hole = Holes[i];
                area -= PolygonChecks.ValidateRing(hole);
                Guard.Require((!contour.HasArcs||(contour.Contains(hole[0])&&!contour.Touches(hole)))&&PolygonChecks.Inside(hole[0], outer) && !PolygonChecks.RingsTouch(hole, outer), "Отверстие выходит за контур листа.");
                for (int j = 0; j < i; j++)
                    Guard.Require(!PolygonChecks.RingsTouch(hole, Holes[j]) && !PolygonChecks.Inside(hole[0], Holes[j]) && !PolygonChecks.Inside(Holes[j][0], hole), "Отверстия пересекаются или вложены.");
            }
            for (int i = 0; i < RoundHoles.Count; i++)
            {
                var h = RoundHoles[i];
                Guard.Require(h != null && PolygonChecks.ValidPoint(h.Center) && Guard.Positive(h.Radius), "Неверное круглое отверстие.");
                Guard.Require((!contour.HasArcs||(contour.Contains(h.Center)&&contour.DistanceToBoundary(h.Center)>h.Radius+PolygonChecks.Eps))&&PolygonChecks.Inside(h.Center, outer) && PolygonChecks.DistanceToRing(h.Center, outer) > h.Radius + PolygonChecks.Eps, "Круглое отверстие выходит за контур.");
                foreach (var ring in Holes)
                    Guard.Require(!PolygonChecks.Inside(h.Center, ring) && PolygonChecks.DistanceToRing(h.Center, ring) > h.Radius + PolygonChecks.Eps, "Отверстия пересекаются.");
                for (int j = 0; j < i; j++)
                    Guard.Require(PolygonChecks.Distance(h.Center, RoundHoles[j].Center) > h.Radius + RoundHoles[j].Radius + PolygonChecks.Eps, "Круглые отверстия пересекаются.");
                area -= Math.PI * h.Radius * h.Radius;
            }
            Guard.Require(Guard.Positive(area), "Неверная площадь листа.");
            return area;
        }
    }
    public sealed class RoundHole
    {
        public Point2 Center { get; set; } = new Point2();
        public double Radius { get; set; }
    }
    internal static class PolygonChecks
    {
        internal const double Eps = 1e-7; // mm
        internal static bool ValidPoint(Point2 p) => p != null && Guard.Finite(p.X) && Guard.Finite(p.Y) && Math.Abs(p.X) <= 1e7 && Math.Abs(p.Y) <= 1e7;
        internal static double Distance(Point2 a, Point2 b) => Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
        private static double Cross(Point2 a, Point2 b, Point2 c) => (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        private static int Side(Point2 a, Point2 b, Point2 c)
        {
            double x = Cross(a,b,c), tolerance = Eps * Distance(a,b);
            return x > tolerance ? 1 : x < -tolerance ? -1 : 0;
        }
        private static double SegmentDistance(Point2 p, Point2 a, Point2 b)
        {
            double x=b.X-a.X, y=b.Y-a.Y;
            double t=Math.Max(0,Math.Min(1,((p.X-a.X)*x+(p.Y-a.Y)*y)/(x*x+y*y)));
            return Distance(p,new Point2(a.X+t*x,a.Y+t*y));
        }
        private static bool Touch(Point2 a, Point2 b, Point2 c, Point2 d)
        {
            if (Side(a,b,c)*Side(a,b,d)<0 && Side(c,d,a)*Side(c,d,b)<0) return true;
            return SegmentDistance(a,c,d)<=Eps || SegmentDistance(b,c,d)<=Eps || SegmentDistance(c,a,b)<=Eps || SegmentDistance(d,a,b)<=Eps;
        }
        internal static double ValidateRing(List<Point2> ring)
        {
            Guard.Require(ring != null && ring.Count >= 3 && ring.Count <= 4096 && ring.All(ValidPoint), "Неверные вершины контура.");
            int n=ring.Count;
            double twice=0;
            for(int i=0;i<n;i++)
            {
                var a=ring[i]; var b=ring[(i+1)%n]; var c=ring[(i+2)%n];
                Guard.Require(Distance(a,b)>Eps, "Нулевая сторона контура.");
                twice+=Cross(ring[0],a,b);
                // Reject overlapping adjacent segments (backtracking).
                if (Side(a,b,c)==0)
                    Guard.Require((b.X-a.X)*(c.X-b.X)+(b.Y-a.Y)*(c.Y-b.Y)>0, "Наложение сторон контура.");
            }
            for(int i=0;i<n;i++)
                for(int j=i+2;j<n;j++)
                    if (!(i==0 && j==n-1))
                        Guard.Require(!Touch(ring[i],ring[(i+1)%n],ring[j],ring[(j+1)%n]), "Самопересечение контура.");
            double area=Math.Abs(twice)/2;
            Guard.Require(Guard.Finite(area) && area>Eps*Eps, "Нулевая площадь контура.");
            return area;
        }
        internal static bool RingsTouch(List<Point2> a,List<Point2> b)
        {
            for(int i=0;i<a.Count;i++)
                for(int j=0;j<b.Count;j++)
                    if(Touch(a[i],a[(i+1)%a.Count],b[j],b[(j+1)%b.Count])) return true;
            return false;
        }
        internal static double DistanceToRing(Point2 p,List<Point2> ring)
        {
            double d=double.PositiveInfinity;
            for(int i=0;i<ring.Count;i++) d=Math.Min(d,SegmentDistance(p,ring[i],ring[(i+1)%ring.Count]));
            return d;
        }
        internal static bool Inside(Point2 p,List<Point2> ring)
        {
            bool inside=false;
            for(int i=0;i<ring.Count;i++)
            {
                var a=ring[i]; var b=ring[(i+1)%ring.Count];
                if ((a.Y>p.Y)!=(b.Y>p.Y) && p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X) inside=!inside;
            }
            return inside;
        }
    }

    // Symmetric parallel or tapered-flange section, local Z axis. Optional tabulated area
    // overrides the idealized rectangular section for material takeoff only.
    public sealed class IBeamShape
    {
        public string Profile { get; set; } = "";
        public double Height { get; set; }
        public double Width { get; set; }
        public double WebThickness { get; set; }
        public double FlangeThickness { get; set; }
        public double FlangeSlope { get; set; }
        public double Length { get; set; }
        public double? CatalogAreaMm2 { get; set; }
        public double RootRadius { get; set; }
        public double? CatalogMassKgPerM { get; set; }
        public string CatalogStandard { get; set; }
        public void Validate()
        {
            Guard.Require(Guard.Positive(Height) && Guard.Positive(Width) && Guard.Positive(WebThickness) && Guard.Positive(FlangeThickness) && Guard.Positive(Length)
                && WebThickness < Width && FlangeThickness < Height/2, "Неверные размеры двутавра.");
            Guard.Require(Guard.Finite(FlangeSlope)&&FlangeSlope>=0&&FlangeSlope<=0.2&&BeamSection.FlangeAt(this,Width/2)>0&&BeamSection.FlangeAt(this,WebThickness/2)<Height/2,"Неверный уклон полок двутавра.");
            Guard.Require(Guard.Finite(RootRadius)&&RootRadius>=0&&RootRadius<=(Width-WebThickness)/2&&2*RootRadius<=Height-2*FlangeThickness,"Неверный радиус сопряжения.");
            Guard.Require(!CatalogMassKgPerM.HasValue || (Guard.Positive(CatalogMassKgPerM.Value)&&Guard.Text(CatalogStandard)&&CatalogAreaMm2.HasValue),"Неверная масса сортамента.");
            Guard.Require(!CatalogAreaMm2.HasValue || (Guard.Text(Profile) && Guard.Positive(CatalogAreaMm2.Value) && CatalogAreaMm2.Value <= Height*Width), "Неверная площадь сортамента.");
            Guard.Require(Guard.Positive(CatalogAreaMm2 ?? (2*Width*FlangeThickness+(Height-2*FlangeThickness)*WebThickness+(4-Math.PI)*RootRadius*RootRadius)), "Неверная площадь двутавра.");
        }
        public double AreaMm2() { Validate(); return CatalogAreaMm2 ?? (FlangeSlope!=0?BeamSection.Contour(this).AreaMm2:(2*Width*FlangeThickness+(Height-2*FlangeThickness)*WebThickness+(4-Math.PI)*RootRadius*RootRadius)); }
    }

    // Centerline polyline with a radius at each intermediate vertex (0 is allowed only for straight continuation).
    // Tangent circular fillets are accounted for in developed length.
    public sealed class RebarShape
    {
        public double Diameter { get; set; }
        public List<Vector3> Points { get; set; } = new List<Vector3>();
        public List<double> BendRadii { get; set; } = new List<double>();
        public void Validate() { CenterlineLengthMm(); }
        public double CenterlineLengthMm()
        {
            Guard.Require(Guard.Positive(Diameter) && Points != null && Points.Count >= 2 && BendRadii != null && BendRadii.Count == Points.Count-2 && Points.All(p=>p!=null && p.IsFinite()), "Неверная траектория стержня.");
            int n=Points.Count;
            var lengths=new double[n-1]; var dirs=new Vector3[n-1]; var trim=new double[n]; double sum=0, arcs=0;
            for(int i=0;i<n-1;i++)
            {
                var a=Points[i]; var b=Points[i+1]; var d=new Vector3(b.X-a.X,b.Y-a.Y,b.Z-a.Z);
                double l=Math.Sqrt(d.Dot(d));
                Guard.Require(Guard.Positive(l) && l>1e-7, "Нулевая длина участка стержня.");
                lengths[i]=l; dirs[i]=new Vector3(d.X/l,d.Y/l,d.Z/l); sum+=l;
            }
            for(int i=1;i<n-1;i++)
            {
                double r=BendRadii[i-1];
                Guard.Require(Guard.Finite(r) && r>=0, "Неверный радиус гиба.");
                double angle=Math.Acos(Math.Max(-1,Math.Min(1,dirs[i-1].Dot(dirs[i]))));
                Guard.Require(angle<Math.PI-1e-8, "Разворот стержня на 180 градусов не поддерживается.");
                if(angle>1e-8)
                {
                    Guard.Require(r>Diameter/2, "Радиус по оси гиба должен превышать радиус стержня.");
                    trim[i]=r*Math.Tan(angle/2); arcs+=r*angle;
                }
            }
            for(int i=0;i<n-1;i++)
                Guard.Require(trim[i]+trim[i+1]<=lengths[i], "Гибы не помещаются на участке стержня.");
            double result=sum-2*trim.Sum()+arcs;
            Guard.Require(Guard.Positive(result), "Неверная длина стержня.");
            return result;
        }
    }

    [DataContract]
    public sealed class PartInstance
    {
        [DataMember]
        public Guid Id { get; set; } = Guid.NewGuid();
        [DataMember]
        public Guid PartId { get; set; }
        [DataMember]
        public RigidPlacement Placement { get; set; } = new RigidPlacement();
        // Keep the instance identity when a solved transition no longer needs this shim.
        [DataMember(EmitDefaultValue=false)]
        public bool Inactive { get; set; }
    }
    public sealed class Vector3
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public Vector3() { }
        public Vector3(double x, double y, double z) { X = x; Y = y; Z = z; }
        internal bool IsFinite() => Guard.Finite(X) && Guard.Finite(Y) && Guard.Finite(Z);
        internal double Dot(Vector3 b) => X * b.X + Y * b.Y + Z * b.Z;
        internal Vector3 Cross(Vector3 b) => new Vector3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    }
    public sealed class RigidPlacement
    {
        public Vector3 Origin { get; set; } = new Vector3();
        public Vector3 AxisX { get; set; } = new Vector3(1, 0, 0);
        public Vector3 AxisY { get; set; } = new Vector3(0, 1, 0);
        public void Validate()
        {
            const double eps = 1e-9;
            Guard.Require(Origin != null && AxisX != null && AxisY != null && Origin.IsFinite() && AxisX.IsFinite() && AxisY.IsFinite(), "Некорректные координаты детали.");
            Guard.Require(Math.Abs(AxisX.Dot(AxisX) - 1) <= eps && Math.Abs(AxisY.Dot(AxisY) - 1) <= eps && Math.Abs(AxisX.Dot(AxisY)) <= eps, "Оси должны быть ортонормированными.");
        }
        public static RigidPlacement FromThreePoints(Vector3 origin,Vector3 right,Vector3 upper,bool reverse=false)
        {
            Guard.Require(origin!=null&&right!=null&&upper!=null&&origin.IsFinite()&&right.IsFinite()&&upper.IsFinite(),"Некорректные точки плоскости.");
            var a=new Vector3(right.X-origin.X,right.Y-origin.Y,right.Z-origin.Z);
            var b=new Vector3(upper.X-origin.X,upper.Y-origin.Y,upper.Z-origin.Z);
            double l=Math.Sqrt(a.Dot(a)),m=Math.Sqrt(b.Dot(b));
            Guard.Require(Guard.Finite(l)&&Guard.Finite(m)&&l>1e-6&&m>1e-6,"Точки плоскости должны различаться.");
            var x=new Vector3(a.X/l,a.Y/l,a.Z/l);
            var n=x.Cross(new Vector3(b.X/m,b.Y/m,b.Z/m));
            double h=Math.Sqrt(n.Dot(n));
            Guard.Require(Guard.Finite(h)&&h>1e-9&&m*h>1e-6,"Точки плоскости не должны лежать на одной прямой.");
            var z=new Vector3(n.X/h,n.Y/h,n.Z/h);
            var y=z.Cross(x);
            if(reverse)y=new Vector3(-y.X,-y.Y,-y.Z);
            var frame=new RigidPlacement{Origin=new Vector3(origin.X,origin.Y,origin.Z),AxisX=x,AxisY=y};
            frame.Validate();return frame;
        }
        public RigidPlacement RelativeTo(RigidPlacement parent)
        {
            Validate();parent.Validate();
            var z=parent.AxisX.Cross(parent.AxisY);
            Func<Vector3,Vector3> local=v=>new Vector3(v.Dot(parent.AxisX),v.Dot(parent.AxisY),v.Dot(z));
            var d=new Vector3(Origin.X-parent.Origin.X,Origin.Y-parent.Origin.Y,Origin.Z-parent.Origin.Z);
            var result=new RigidPlacement{Origin=local(d),AxisX=local(AxisX),AxisY=local(AxisY)};
            result.Validate();return result;
        }
        public RigidPlacement InParent(RigidPlacement parent)
        {
            Validate();parent.Validate();
            var z=parent.AxisX.Cross(parent.AxisY);
            Func<Vector3,Vector3> world=v=>new Vector3(
                parent.AxisX.X*v.X+parent.AxisY.X*v.Y+z.X*v.Z,
                parent.AxisX.Y*v.X+parent.AxisY.Y*v.Y+z.Y*v.Z,
                parent.AxisX.Z*v.X+parent.AxisY.Z*v.Y+z.Z*v.Z);
            var result=new RigidPlacement{Origin=parent.ToWorld(Origin),AxisX=world(AxisX),AxisY=world(AxisY)};
            result.Validate();return result;
        }
        public Vector3 ToWorld(Vector3 local)
        {
            Validate();
            Guard.Require(local != null && local.IsFinite(), "Неверная локальная точка.");
            var z = AxisX.Cross(AxisY);
            var p = new Vector3(Origin.X + AxisX.X * local.X + AxisY.X * local.Y + z.X * local.Z,
                Origin.Y + AxisX.Y * local.X + AxisY.Y * local.Y + z.Y * local.Z,
                Origin.Z + AxisX.Z * local.X + AxisY.Z * local.Y + z.Z * local.Z);
            Guard.Require(p.IsFinite(), "Переполнение координат.");
            return p;
        }
    }
    // Plane fitted from a polygon in world coordinates, independent of the editor UCS.
    public static class ContourPlane
    {
        public const double ToleranceMm=1e-6;
        static Vector3 Sub(Vector3 a,Vector3 b)=>new Vector3(a.X-b.X,a.Y-b.Y,a.Z-b.Z);
        static Vector3 Scale(Vector3 a,double s)=>new Vector3(a.X*s,a.Y*s,a.Z*s);
        static Vector3 Unit(Vector3 a)
        {
            double n=Math.Sqrt(a.Dot(a));
            Guard.Require(Guard.Positive(n),"Не удалось определить плоскость контура.");
            return Scale(a,1/n);
        }
        public static RigidPlacement Fit(IList<Vector3> points,Vector3 preferredNormal)
        {
            Guard.Require(points!=null&&points.Count>=3&&points.All(p=>p!=null&&p.IsFinite()),"Неверные точки контура.");
            var origin=points[0];
            var vectors=points.Skip(1).Select(p=>Sub(p,origin)).ToList();
            var longest=vectors.OrderByDescending(v=>v.Dot(v)).First();
            Guard.Require(longest.Dot(longest)>ToleranceMm*ToleranceMm,"Контур вырожден.");
            var x=Unit(longest);
            var cross=vectors.Select(v=>x.Cross(v)).OrderByDescending(v=>v.Dot(v)).First();
            Guard.Require(cross.Dot(cross)>ToleranceMm*ToleranceMm,"Точки контура лежат на одной прямой.");
            var z=Unit(cross);
            var normal=preferredNormal!=null&&preferredNormal.IsFinite()&&preferredNormal.Dot(preferredNormal)>0?Unit(preferredNormal):new Vector3(0,0,1);
            double dot=z.Dot(normal);
            // For perpendicular normals use a deterministic world-axis sign.
            if(Math.Abs(dot)<1e-9)
                dot=Math.Abs(z.X)>=Math.Abs(z.Y)&&Math.Abs(z.X)>=Math.Abs(z.Z)?z.X:Math.Abs(z.Y)>=Math.Abs(z.Z)?z.Y:z.Z;
            if(dot<0)z=Scale(z,-1);
            var y=Unit(z.Cross(x));
            var frame=new RigidPlacement {Origin=new Vector3(origin.X,origin.Y,origin.Z),AxisX=x,AxisY=y};
            frame.Validate();
            foreach(var p in points)Project(frame,p);
            return frame;
        }
        public static Point2 Project(RigidPlacement frame,Vector3 point)
        {
            frame.Validate();
            Guard.Require(point!=null&&point.IsFinite(),"Неверная точка контура.");
            var v=Sub(point,frame.Origin);
            Guard.Require(Math.Abs(v.Dot(frame.AxisX.Cross(frame.AxisY)))<=ToleranceMm,"Контур и отверстия должны лежать в одной плоскости.");
            return new Point2(v.Dot(frame.AxisX),v.Dot(frame.AxisY));
        }
    }

    public sealed class AssemblySpecRow
    {
        public Guid PartId { get; set; }
        public string Position { get; set; }
        public string Name { get; set; }
        public PartKind Kind { get; set; }
        public string Material { get; set; }
        public int Count { get; set; }
        public double UnitMassKg { get; set; }
        public double TotalMassKg { get; set; }
    }
    internal static class Guard
    {
        internal static bool Finite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
        internal static bool Positive(double d) => Finite(d) && d > 0;
        internal static bool Text(string s) => !string.IsNullOrWhiteSpace(s);
        internal static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    }
}
