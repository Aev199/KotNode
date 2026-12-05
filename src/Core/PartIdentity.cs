using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace KotNode.Core
{
    // Manufacturing data only: instance placement, node, names and local position
    // numbers are deliberately absent. Numbers are normalized to nine decimal places.
    public static class PartIdentity
    {
        static string N(double v){double rounded=Math.Round(v,9,MidpointRounding.AwayFromZero);return rounded==0?"0":rounded.ToString("0.#########",CultureInfo.InvariantCulture);}
        static string Record(params string[] parts)=>string.Concat(parts.Select(p=>p.Length+":"+p));
        static string Canonical(object value)
        {
            if(value==null)return "null";
            if(value is string text)return Record(text.Trim().ToUpperInvariant());
            if(value is double d)return N(d);
            if(value is Enum)return Convert.ToInt32(value).ToString(CultureInfo.InvariantCulture);
            if(value is bool b)return b?"true":"false";
            if(value is IEnumerable list)return Record(list.Cast<object>().Select(Canonical).ToArray());
            if(value.GetType().IsPrimitive||value is decimal)return Convert.ToString(value,CultureInfo.InvariantCulture);
            return Record(value.GetType().GetProperties(BindingFlags.Public|BindingFlags.Instance)
                .Where(p=>p.CanRead&&p.CanWrite&&p.GetIndexParameters().Length==0&&
                    !(value is BeamFlangeNotch notch&&!notch.OpenAtEnd&&p.Name==nameof(BeamFlangeNotch.OpenAtEnd))&&
                    !(value is PlatePipeEdge edge&&edge.StretchX==0&&p.Name==nameof(PlatePipeEdge.StretchX)))
                .OrderBy(p=>p.Name,StringComparer.Ordinal)
                .Select(p=>Record(p.Name,Canonical(p.GetValue(value,null)))).ToArray());
        }
        static string Bar(RebarShape bar)
        {
            Func<List<Vector3>,List<double>,string> encode=(points,radii)=>{
                var values=new List<string>{N(bar.Diameter),Canonical(radii)};
                // Pair distances distinguish every bend, including out-of-plane paths.
                for(int i=0;i<points.Count;i++)for(int j=i+1;j<points.Count;j++)
                {var a=points[i];var b=points[j];values.Add(N(Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2)+Math.Pow(a.Z-b.Z,2))));}
                var origin=points[0];Func<Vector3,Vector3> sub=p=>new Vector3(p.X-origin.X,p.Y-origin.Y,p.Z-origin.Z);
                var first=sub(points[1]);int hand=0;
                for(int j=2;j<points.Count&&hand==0;j++)
                {
                    var normal=first.Cross(sub(points[j]));double length=Math.Sqrt(normal.Dot(normal));
                    if(length<1e-9)continue;
                    for(int k=j+1;k<points.Count;k++)
                    {
                        var v=sub(points[k]);double volume=normal.Dot(v);
                        if(Math.Abs(volume)>1e-9*length*Math.Sqrt(v.Dot(v))){hand=Math.Sign(volume);break;}
                    }
                    break;
                }
                values.Add(hand.ToString(CultureInfo.InvariantCulture));
                return Record(values.ToArray());
            };
            var pointsCopy=bar.Points.ToList();var radiiCopy=bar.BendRadii.ToList();
            for(int i=1;i<pointsCopy.Count-1;)
            {
                var a=pointsCopy[i-1];var b=pointsCopy[i];var c=pointsCopy[i+1];
                var u=new Vector3(b.X-a.X,b.Y-a.Y,b.Z-a.Z);var v=new Vector3(c.X-b.X,c.Y-b.Y,c.Z-b.Z);
                var cross=u.Cross(v);
                if(u.Dot(v)>0&&cross.Dot(cross)<=1e-18*u.Dot(u)*v.Dot(v))
                {pointsCopy.RemoveAt(i);radiiCopy.RemoveAt(i-1);}
                else i++;
            }
            var forward=encode(pointsCopy,radiiCopy);
            var reverse=encode(pointsCopy.AsEnumerable().Reverse().ToList(),radiiCopy.AsEnumerable().Reverse().ToList());
            return string.CompareOrdinal(forward,reverse)<=0?forward:reverse;
        }
        public static string Key(PartDefinition part)
        {
            part.Validate();string shape;
            switch(part.Kind)
            {
                case PartKind.RectangularPlate:
                    shape=Polygon(new PolygonPlateShape{Thickness=part.Plate.Thickness,Outer=new List<Point2>{
                        new Point2(0,0),new Point2(part.Plate.Length,0),new Point2(part.Plate.Length,part.Plate.Width),new Point2(0,part.Plate.Width)}});break;
                case PartKind.PolygonPlate:shape=Polygon(part.PolygonPlate);break;
                case PartKind.Rebar:shape=Bar(part.Rebar);break;
                case PartKind.Pipe:shape=Canonical(part.Pipe);break;
                case PartKind.IBeam:shape=Canonical(part.IBeam);break;
                default:shape=Canonical(part.CurvedPlate);break;
            }
            string data=Record(part.Kind==PartKind.RectangularPlate||part.Kind==PartKind.PolygonPlate?"FLAT_PLATE":Canonical(part.Kind),part.Material.Trim().ToUpperInvariant(),N(part.DensityKgM3),shape,
                MemberEndCuts.HasCuts(part)?Canonical(part.EndCuts):"none",
                Record((part.FlangeNotches??new List<BeamFlangeNotch>()).Select(Canonical).OrderBy(n=>n,StringComparer.Ordinal).ToArray()));
            if(part.UpperHalfBeam)data=Record(data,"upper-half-beam");
            using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(data)));
        }
        static string Polygon(PolygonPlateShape plate)
        {
            var contour=plate.Contour();var points=contour.ControlPoints;var candidates=new List<string>();
            var upper=plate.SideBevel==null&&plate.PipeEdge?.Oblique==null?null:plate.UpperContour();
            for(int k=0;k<points.Count*2;k++)
            {
                var origin=points[k%points.Count];var next=points[(k%points.Count+(k<points.Count?1:points.Count-1))%points.Count];
                double dx=next.X-origin.X,dy=next.Y-origin.Y,len=Math.Sqrt(dx*dx+dy*dy);
                if(len<1e-9)continue;
                Func<Point2,string> at=p=>Record(N(((p.X-origin.X)*dx+(p.Y-origin.Y)*dy)/len),N((-(p.X-origin.X)*dy+(p.Y-origin.Y)*dx)/len));
                Func<IList<Point2>,IList<double>,string> loop=(ps,bulges)=>{
                    var edges=new List<string>();
                    for(int i=0;i<ps.Count;i++)
                    {
                        var a=at(ps[i]);var b=at(ps[(i+1)%ps.Count]);double u=bulges==null?0:bulges[i];
                        var f=Record(a,b,N(u));var r=Record(b,a,N(-u));edges.Add(string.CompareOrdinal(f,r)<=0?f:r);
                    }
                    return Record(edges.OrderBy(e=>e,StringComparer.Ordinal).ToArray());
                };
                string face=Record(loop(points,contour.Bulges),
                    Record(plate.Holes.Select(h=>loop(h,null)).OrderBy(h=>h,StringComparer.Ordinal).ToArray()),
                    Record(plate.RoundHoles.Select(h=>Record(at(h.Center),N(h.Radius))).OrderBy(h=>h,StringComparer.Ordinal).ToArray()));
                candidates.Add(upper==null?face:Record(face,loop(upper.ControlPoints,upper.Bulges)));
            }
            return Record(N(plate.Thickness),Canonical(plate.MassBasis),N(plate.MassBasis==PlateMassBasis.ExplicitRectangle?Math.Min(plate.BlankLength,plate.BlankWidth):0),N(plate.MassBasis==PlateMassBasis.ExplicitRectangle?Math.Max(plate.BlankLength,plate.BlankWidth):0),candidates.OrderBy(c=>c,StringComparer.Ordinal).First());
        }
    }
}
