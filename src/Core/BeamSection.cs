using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Tapered flanges use the nominal thickness at the middle of the cantilever.
    // The tabulated area/mass remain authoritative for accounting.
    public static class BeamSection
    {
        public static double FlangeAt(IBeamShape b,double x)
            =>b.FlangeThickness+b.FlangeSlope*((b.Width+b.WebThickness)/4-Math.Abs(x));
        public static PlateContour Contour(IBeamShape b,IEnumerable<BeamFlangeNotch> notches=null)
        {
            b.Validate();double w=b.Width/2,h=b.Height/2,s=b.WebThickness/2;
            var p=new List<Point2>{new Point2(-w,-h),new Point2(w,-h),new Point2(w,-h+FlangeAt(b,w)),new Point2(s,-h+FlangeAt(b,s)),
                new Point2(s,h-FlangeAt(b,s)),new Point2(w,h-FlangeAt(b,w)),new Point2(w,h),new Point2(-w,h),
                new Point2(-w,h-FlangeAt(b,w)),new Point2(-s,h-FlangeAt(b,s)),new Point2(-s,-h+FlangeAt(b,s)),new Point2(-w,-h+FlangeAt(b,w))};
            foreach(var cut in notches??Enumerable.Empty<BeamFlangeNotch>())
            {
                int first=BeamFlangeNotches.Upper(cut.Wing)?(BeamFlangeNotches.Positive(cut.Wing)?5:7):(BeamFlangeNotches.Positive(cut.Wing)?1:11);
                int second=(first+1)%12;double x=BeamFlangeNotches.Positive(cut.Wing)?w-cut.Width:-w+cut.Width;
                foreach(int index in new[]{first,second})
                {
                    p[index].X=x;
                    if(index==2||index==11)p[index].Y=-h+FlangeAt(b,x);
                    if(index==5||index==8)p[index].Y=h-FlangeAt(b,x);
                }
            }
            var shape=new PolygonPlateShape{Thickness=1,Outer=p};
            if(b.RootRadius>0)foreach(int i in new[]{3,4,9,10})shape.Corners.Add(new PlateCorner{VertexIndex=i,Kind=PlateCornerKind.Fillet,Size=b.RootRadius});
            return PlateCorners.Build(shape);
        }
    }
}
