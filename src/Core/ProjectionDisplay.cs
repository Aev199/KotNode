using System;
using System.Collections.Generic;
using System.Linq;
namespace KotNode.Core
{
    // Display geometry only. Editing and annotations keep the original source curves.
    public static class ProjectionDisplay
    {
        const double Tol=1e-4;
        sealed class Support
        {
            public ParametricProjection.Curve2 Sample;
            public double Ux,Uy,Normal;
            public List<Tuple<double,double>> Intervals=new List<Tuple<double,double>>();
        }
        static List<ParametricProjection.Curve2> Union(IEnumerable<ParametricProjection.Curve2> source)
        {
            var groups=new Dictionary<Tuple<double,double,long>,List<Support>>();
            foreach(var c in source)
            {
                double dx=c.X1-c.X0,dy=c.Y1-c.Y0,len=Math.Sqrt(dx*dx+dy*dy);if(len<Tol)continue;
                double ux=dx/len,uy=dy/len;
                if(ux< -1e-10||Math.Abs(ux)<=1e-10&&uy<0){ux=-ux;uy=-uy;}
                double normal=-uy*c.X0+ux*c.Y0;
                double qx=Math.Round(ux,8),qy=Math.Round(uy,8);long bucket=(long)Math.Floor(normal/Tol);
                Support match=null;
                for(int j=-1;j<=1&&match==null;j++)
                    if(groups.TryGetValue(Tuple.Create(qx,qy,bucket+j),out var near))
                        match=near.FirstOrDefault(g=>Math.Abs(g.Normal-normal)<=Tol&&
                            Math.Abs(g.Ux*uy-g.Uy*ux)<1e-8);
                if(match==null)
                {
                    var key=Tuple.Create(qx,qy,bucket);
                    if(!groups.TryGetValue(key,out var list)){list=new List<Support>();groups.Add(key,list);}
                    match=new Support{Sample=c,Ux=ux,Uy=uy,Normal=normal};list.Add(match);
                }
                double a=c.X0*match.Ux+c.Y0*match.Uy,b=c.X1*match.Ux+c.Y1*match.Uy;
                match.Intervals.Add(Tuple.Create(Math.Min(a,b),Math.Max(a,b)));
            }
            var result=new List<ParametricProjection.Curve2>();
            foreach(var g in groups.Values.SelectMany(x=>x))
            {
                var spans=g.Intervals.OrderBy(x=>x.Item1).ToList();
                double lo=spans[0].Item1,hi=spans[0].Item2;
                void Add()=>result.Add(new ParametricProjection.Curve2{InstanceId=g.Sample.InstanceId,Hidden=true,Cut=g.Sample.Cut,
                    X0=g.Ux*lo-g.Uy*g.Normal,Y0=g.Uy*lo+g.Ux*g.Normal,
                    X1=g.Ux*hi-g.Uy*g.Normal,Y1=g.Uy*hi+g.Ux*g.Normal});
                foreach(var span in spans.Skip(1))
                    if(span.Item1<=hi+Tol)hi=Math.Max(hi,span.Item2);
                    else{Add();lo=span.Item1;hi=span.Item2;}
                Add();
            }
            return result;
        }
        sealed class Node
        {
            public Point2 Point;
            public List<int> Edges=new List<int>();
        }
        static List<CurveChain> Connect(List<ParametricProjection.Curve2> lines)
        {
            var nodes=new List<Node>();var buckets=new Dictionary<Tuple<long,long>,List<int>>();
            const double join=1e-3;
            int NodeAt(double x,double y)
            {
                long bx=(long)Math.Floor(x/join),by=(long)Math.Floor(y/join);
                for(int a=-1;a<=1;a++)for(int b=-1;b<=1;b++)
                    if(buckets.TryGetValue(Tuple.Create(bx+a,by+b),out var near))foreach(int i in near)
                    {var p=nodes[i].Point;if((p.X-x)*(p.X-x)+(p.Y-y)*(p.Y-y)<=join*join)return i;}
                int id=nodes.Count;nodes.Add(new Node{Point=new Point2(x,y)});
                var key=Tuple.Create(bx,by);if(!buckets.TryGetValue(key,out var list)){list=new List<int>();buckets.Add(key,list);}list.Add(id);return id;
            }
            var ends=lines.Select(c=>Tuple.Create(NodeAt(c.X0,c.Y0),NodeAt(c.X1,c.Y1))).ToList();
            for(int i=0;i<lines.Count;i++){nodes[ends[i].Item1].Edges.Add(i);nodes[ends[i].Item2].Edges.Add(i);}
            var used=new bool[lines.Count];var result=new List<CurveChain>();
            void Walk(int edge,int start)
            {
                var segments=new List<ParametricProjection.Curve2>();int node=start;
                while(!used[edge])
                {
                    used[edge]=true;var c=lines[edge];int next;
                    if(node==ends[edge].Item1){segments.Add(c);next=ends[edge].Item2;}
                    else{var reverse=new ParametricProjection.Curve2{InstanceId=c.InstanceId,Hidden=true,Cut=c.Cut,X0=c.X1,Y0=c.Y1,X1=c.X0,Y1=c.Y0};segments.Add(reverse);next=ends[edge].Item1;}
                    node=next;if(node==start||nodes[node].Edges.Count!=2)break;
                    int candidate=nodes[node].Edges[0]==edge?nodes[node].Edges[1]:nodes[node].Edges[0];
                    if(used[candidate])break;edge=candidate;
                }
                var first=segments[0];
                result.Add(new CurveChain{InstanceId=first.InstanceId,Hidden=true,Cut=first.Cut,Closed=node==start,
                    IsFullLoop=node==start,TotalLength=segments.Sum(ViewLineOverrides.CurveLength),Segments=segments});
            }
            for(int i=0;i<lines.Count;i++)
                if(!used[i]&&(nodes[ends[i].Item1].Edges.Count!=2||nodes[ends[i].Item2].Edges.Count!=2))
                    Walk(i,nodes[ends[i].Item1].Edges.Count!=2?ends[i].Item1:ends[i].Item2);
            for(int i=0;i<lines.Count;i++)if(!used[i])Walk(i,ends[i].Item1);
            return result;
        }
        public static List<CurveChain> Chains(IEnumerable<ParametricProjection.Curve2> source,Func<ParametricProjection.Curve2,string> appearance)
        {
            var raw=source.ToList();
            var result=ViewLineOverrides.Chain(raw.Where(c=>!c.Hidden||c.Circular));
            foreach(var group in raw.Where(c=>c.Hidden&&!c.Circular).GroupBy(appearance))result.AddRange(Connect(Union(group)));
            return result;
        }
    }
}
