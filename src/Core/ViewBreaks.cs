using System;
using System.Collections.Generic;
using System.IO;
namespace KotNode.Core
{
    public sealed class ViewBreak
    {
        public Guid Id { get; set; }=Guid.NewGuid();
        public ViewAnchor A { get; set; }
        public ViewAnchor B { get; set; }
        public double AmplitudeRatio { get; set; }=.08;
        public int Side { get; set; }=1;
    }
    public static class ViewBreaks
    {
        // Conventional S-shaped pipe end, independent of model and material quantities.
        public static List<Point2> Build(ViewBreak item,IList<ParametricProjection.Curve2> curves,AssemblyMark mark,IEnumerable<Guid> omittedInstances=null)
        {
            ViewAnnotations.ValidateAnchor(item.A);ViewAnnotations.ValidateAnchor(item.B);
            if(item.Id==Guid.Empty||!Guard.Finite(item.AmplitudeRatio)||item.AmplitudeRatio<=0||item.AmplitudeRatio>.5||Math.Abs(item.Side)!=1)
                throw new InvalidDataException("Неверные параметры линии обрыва.");
            var lifecycle=new AnnotationLifecycle(mark,null,omittedInstances);
            if(AnnotationLifecycle.Combine(new[]{lifecycle.Anchor(item.A),lifecycle.Anchor(item.B)})!=AnnotationReferenceState.Active)return new List<Point2>();
            var a=ViewAnnotations.ResolveAnchor(item.A,curves,null,1,out _,null,mark);
            var b=ViewAnnotations.ResolveAnchor(item.B,curves,null,1,out _,null,mark);
            var points=new List<Point2>();if(a==null||b==null)return points;
            double dx=b.X-a.X,dy=b.Y-a.Y,len=Math.Sqrt(dx*dx+dy*dy);if(len<1e-6)return points;
            for(int i=0;i<=64;i++)
            {
                double t=i/64.0,h=Math.Sin(t*2*Math.PI)*item.AmplitudeRatio*item.Side;
                points.Add(new Point2(a.X+t*dx-h*dy,a.Y+t*dy+h*dx));
            }
            return points;
        }
    }
}
