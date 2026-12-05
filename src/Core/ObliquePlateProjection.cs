using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    internal static partial class SpatialProjection
    {
        // Split at all angles where a generator reaches a corner. Each
        // resulting cylinder facet is planar and terminates on the actual
        // plate boundaries, including the two curved thickness edges.
        static void AddObliquePlateSides(PartInstance instance,PartDefinition part,bool section,
            Func<Vector3,double,Vector3> world,List<Vector3> lower,List<Vector3> upper,Profile profile,
            PlateContour upperContour,List<Face> faces,List<Segment> candidates)
        {
            var plate=part.PolygonPlate;
            var cut=plate.PipeEdge.Oblique;
            int edge=plate.PipeEdge.EdgeIndex;
            bool left=edge==3;
            double bottom=plate.Outer[0].Y,top=plate.Outer[3].Y,t=plate.Thickness;
            Vector3 At(Vector3 p)=>world(p,p.Z);
            void Line(Vector3 a,Vector3 b,string key,double from=0,double to=1)
                =>AddEdge(candidates,a,b,instance.Id,section,Source(part,key),from,to);
            Face Side(IEnumerable<Vector3> points,string key,double from=0,double to=1)
            {
                var ring=new List<Vector3>();
                foreach(var p in points)
                    if(ring.Count==0||Dist2(p,ring[ring.Count-1])>E*E)ring.Add(p);
                if(ring.Count>1&&Dist2(ring[0],ring[ring.Count-1])<=E*E)ring.RemoveAt(ring.Count-1);
                if(ring.Count<3)return null;
                var face=new Face(ring){CutKey=Source(part,"cut:side:"+key),CutFrom=from,CutTo=to};
                faces.Add(face);
                return face;
            }
            for(int i=0;i<lower.Count;i++)
                Line(lower[i],lower[(i+1)%lower.Count],"bottom:"+profile.EdgeKeys[0][i],profile.EdgeFrom[0][i],profile.EdgeTo[0][i]);
            for(int i=0;i<upper.Count;i++)
                Line(upper[i],upper[(i+1)%upper.Count],"top:"+upperContour.EdgeKeys[i],upperContour.EdgeFrom[i],upperContour.EdgeTo[i]);

            var angles=cut.Angles(bottom,top,t);
            var generators=angles.Select(angle=>cut.Generator(angle,bottom,top,t,left)).ToList();
            double Span(double angle)=>(left?angles.Last()-angle:angle-angles[0])/(angles.Last()-angles[0]);
            Face previous=null;
            for(int i=1;i<generators.Count;i++)
            {
                var a=generators[i-1];var b=generators[i];
                var ring=new[]{At(a.Start),At(b.Start),At(b.End),At(a.End)};
                if(left)Array.Reverse(ring);
                var facet=Side(ring,"outer:"+edge,Span(angles[i-1]),Span(angles[i]));
                if(previous!=null&&facet!=null&&Math.Sign(previous.Normal.Z)!=Math.Sign(facet.Normal.Z))
                    Line(At(a.Start),At(a.End),"outer-v:"+edge+":sil");
                previous=facet;
            }

            var lo=cut.RimVertices(plate,0);var hi=cut.RimVertices(plate,t);
            Vector3 Vertex(List<Point2> ring,int i,double depth)=>world(P(ring[i].X,ring[i].Y),depth);
            int flat=left?1:3,flatNext=(flat+1)%4;
            Side(new[]{Vertex(lo,flat,0),Vertex(lo,flatNext,0),Vertex(hi,flatNext,t),Vertex(hi,flat,t)},"outer:"+flat);
            Line(Vertex(lo,flat,0),Vertex(hi,flat,t),"outer-v:"+flat);
            Line(Vertex(lo,flatNext,0),Vertex(hi,flatNext,t),"outer-v:"+flatNext);
            foreach(bool high in new[]{false,true})
            {
                int fitted=left?(high?3:0):(high?2:1);
                int other=high?5-fitted:1-fitted;
                int wall=high?2:0;
                double y=high?top:bottom;
                var points=generators.SelectMany(g=>new[]{g.Start,g.End})
                    .Where(p=>p.Z>E&&p.Z<t-E&&Math.Abs(p.Y-y)<=E).OrderBy(p=>p.Z).ToList();
                points.Insert(0,new Vector3(lo[fitted].X,y,0));
                points.Add(new Vector3(hi[fitted].X,y,t));
                var curve=points.Select(At).ToList();
                for(int j=1;j<curve.Count;j++)
                    Line(curve[j-1],curve[j],"outer-v:"+fitted,points[j-1].Z/t,points[j].Z/t);
                var wallRing=curve.Concat(new[]{Vertex(hi,other,t),Vertex(lo,other,0)});
                Side(left!=high?wallRing.Reverse():wallRing,"outer:"+wall);
            }
        }
    }
}
