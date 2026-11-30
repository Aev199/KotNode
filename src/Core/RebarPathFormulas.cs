using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace KotNode.Core
{
    public enum RebarBendProfile { Smooth=0, Periodic=1 }
    public sealed class RebarPointExpr
    {
        public string X { get; set; }="0";
        public string Y { get; set; }="0";
        public string Z { get; set; }="0";
    }
    public sealed class RebarPathBinding
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public Guid PartId { get; set; }
        public RebarBendProfile Profile { get; set; }=RebarBendProfile.Periodic;
        public List<RebarPointExpr> Points { get; set; }=new List<RebarPointExpr>();
        // Tooling diameter (internal bend diameter), not the centreline radius.
        public List<string> MandrelDiameters { get; set; }=new List<string>();
    }
    public static class RebarPathFormulas
    {
        public const string Standard="СП 63.13330.2018, п. 10.3.33";
        public static double MinimumMandrel(double diameter,RebarBendProfile profile)
        {
            Guard.Require(Guard.Positive(diameter),"Неверный диаметр стержня.");
            Guard.Require(profile==RebarBendProfile.Smooth||profile==RebarBendProfile.Periodic,"Выберите профиль арматуры для проверки загиба.");
            return diameter*(profile==RebarBendProfile.Smooth?(diameter<20?2.5:4):(diameter<20?5:8));
        }
        public static bool HasBindings(AssemblyMark mark)=>mark.RebarBindings!=null&&mark.RebarBindings.Count>0;
        public static void Validate(AssemblyMark mark)
        {
            var parts=new HashSet<Guid>();var ids=new HashSet<Guid>();
            foreach(var binding in mark.RebarBindings??new List<RebarPathBinding>())
            {
                Guard.Require(binding!=null&&binding.Id!=Guid.Empty&&ids.Add(binding.Id),"Неверная или повторная привязка оси стержня.");
                Guard.Require(parts.Add(binding.PartId),"Несколько привязок управляют осью одного стержня.");
                var part=mark.Parts.SingleOrDefault(p=>p.Id==binding.PartId);
                Guard.Require(part!=null&&part.Kind==PartKind.Rebar,"Привязка оси ссылается на отсутствующий стержень.");
                Guard.Require(binding.Points!=null&&binding.Points.Count>=2&&binding.Points.Count<=32&&binding.Points.All(p=>p!=null),"Ось стержня должна содержать от 2 до 32 точек.");
                Guard.Require(binding.Points.Count==part.Rebar.Points.Count,"Количество точек оси изменилось; создайте новую привязку.");
                Guard.Require(binding.MandrelDiameters!=null&&binding.MandrelDiameters.Count==binding.Points.Count-2,"Число оправок должно соответствовать внутренним вершинам оси.");
                MinimumMandrel(part.Rebar.Diameter,binding.Profile);
            }
        }
        public static int Apply(AssemblyMark mark,IDictionary<string,double> values)
        {
            Validate(mark);int updated=0;
            foreach(var binding in mark.RebarBindings??new List<RebarPathBinding>())
            {
                var part=mark.Parts.Single(p=>p.Id==binding.PartId);
                var shape=part.Rebar;
                var points=binding.Points.Select(p=>new Vector3(FormulaEngine.Evaluate(p.X,values),FormulaEngine.Evaluate(p.Y,values),FormulaEngine.Evaluate(p.Z,values))).ToList();
                var radii=new List<double>();
                double minimum=MinimumMandrel(shape.Diameter,binding.Profile);
                for(int i=1;i<points.Count-1;i++)
                {
                    var a=new Vector3(points[i].X-points[i-1].X,points[i].Y-points[i-1].Y,points[i].Z-points[i-1].Z);
                    var b=new Vector3(points[i+1].X-points[i].X,points[i+1].Y-points[i].Y,points[i+1].Z-points[i].Z);
                    double lenA=Math.Sqrt(a.Dot(a)),lenB=Math.Sqrt(b.Dot(b));
                    Guard.Require(lenA>1e-7&&lenB>1e-7,"Нулевая длина участка оси стержня «"+part.Name+"».");
                    double angle=Math.Acos(Math.Max(-1,Math.Min(1,a.Dot(b)/(lenA*lenB))));
                    double mandrel=FormulaEngine.Evaluate(binding.MandrelDiameters[i-1],values);
                    Guard.Require(Guard.Finite(mandrel)&&mandrel>=0,"Неверный диаметр оправки стержня «"+part.Name+"».");
                    Guard.Require(angle<=1e-8||mandrel+1e-8>=minimum,
                        "Стержень «"+part.Name+"», гиб "+i+": диаметр оправки "+mandrel.ToString("0.###",CultureInfo.InvariantCulture)+
                        " мм меньше "+minimum.ToString("0.###",CultureInfo.InvariantCulture)+" мм по "+Standard+" для выбранного профиля.");
                    radii.Add((mandrel+shape.Diameter)/2);
                }
                shape.Points=points;shape.BendRadii=radii;shape.Validate();updated++;
            }
            return updated;
        }
    }
}
