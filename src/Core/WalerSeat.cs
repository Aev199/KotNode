using System.Collections.Generic;

namespace KotNode.Core
{
    // The support seat retains the upper flange and the upper half of the
    // web. Length and mass continue to refer to the original rolled stock.
    public static class WalerSeat
    {
        internal static void Validate(PartDefinition part)
        {
            if(!part.UpperHalfBeam)return;
            Guard.Require(part.Kind==PartKind.IBeam&&part.IBeam!=null&&!BeamFlangeNotches.HasCuts(part),
                "Столик из верхней части двутавра не допускает вырезы полок.");
        }
    }

    internal static partial class SpatialProjection
    {
        static Profile UpperHalfProfile(Profile original)
        {
            var ring=original.Rings[0];
            var points=new List<Vector3>();
            var keys=new List<string>();
            var vertices=new List<string>();
            var sharp=new List<int>();
            var from=new List<double>();
            var to=new List<double>();
            void Push(Vector3 p,string key,string vertex,bool crease,double e0=0,double e1=1)
            {
                if(points.Count>0&&Dist2(points[points.Count-1],p)<=E*E)return;
                if(crease)sharp.Add(points.Count);
                points.Add(p);keys.Add(key);vertices.Add(vertex);from.Add(e0);to.Add(e1);
            }
            for(int i=0;i<ring.Count;i++)
            {
                int j=(i+1)%ring.Count;
                var a=ring[i];var b=ring[j];
                string edge=original.EdgeKeys[0]?[i]??"edge:"+i;
                double e0=original.EdgeFrom[0]?[i]??0,e1=original.EdgeTo[0]?[i]??1;
                bool crossed=(a.Y<0&&b.Y>0)||(a.Y>0&&b.Y<0);
                double t=crossed?a.Y/(a.Y-b.Y):0;
                double at=e0+(e1-e0)*t;
                if(a.Y>=0)
                    Push(a,edge,original.VertexKeys[0]?[i]??"vertex:"+i,original.Sharp[0].Contains(i),e0,crossed?at:e1);
                if(crossed)
                {
                    var p=Add(a,Mul(Sub(b,a),t));
                    if(b.Y>0)Push(P(p.X,0),edge,"seat:web-enter",true,at,e1);
                    else Push(P(p.X,0),"seat:web-bottom","seat:web-exit",true);
                }
            }
            var profile=new Profile{Length=original.Length};
            profile.Add(points,sharp,keys,from,to,vertices);
            return profile;
        }
    }
}
