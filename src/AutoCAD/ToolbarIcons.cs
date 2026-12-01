using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace KotNode.AutoCAD
{
    internal static class ToolbarIcons
    {
        internal static void Save(string command,int size,string path)
        {
            using(var image=Render(command,size))image.Save(path,ImageFormat.Png);
        }
        internal static Bitmap Render(string command,int size)
        {
            var bmp=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(bmp))
            using(var halo=new Pen(Color.FromArgb(230,245,248,250),2.8f))
            using(var ink=new Pen(Color.FromArgb(29,75,103),1.25f))
            using(var accent=new Pen(Color.FromArgb(26,150,167),1.5f))
            using(var warn=new Pen(Color.FromArgb(190,58,53),1.5f))
            {
                g.Clear(Color.Transparent);g.ScaleTransform(size/16f,size/16f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                Action<float[]> line=p=>{
                    var pts=new PointF[p.Length/2];for(int i=0;i<pts.Length;i++)pts[i]=new PointF(p[2*i],p[2*i+1]);
                    g.DrawLines(halo,pts);g.DrawLines(ink,pts);
                };
                Action<float,float,float,float> rect=(x,y,w,h)=>line(new[]{x,y,x+w,y,x+w,y+h,x,y+h,x,y});
                Action<float,float,float,float> ellipse=(x,y,w,h)=>{g.DrawEllipse(halo,x,y,w,h);g.DrawEllipse(ink,x,y,w,h);};
                Action<Pen,float[]> mark=(p,v)=>{var pts=new PointF[v.Length/2];for(int i=0;i<pts.Length;i++)pts[i]=new PointF(v[2*i],v[2*i+1]);g.DrawLines(halo,pts);g.DrawLines(p,pts);};
                Action<float,float> plus=(x,y)=>{mark(accent,new[]{x-2,y,x+2,y});mark(accent,new[]{x,y-2,x,y+2});};
                Action<float,float> cross=(x,y)=>{mark(warn,new[]{x-2,y-2,x+2,y+2});mark(warn,new[]{x-2,y+2,x+2,y-2});};
                Action<float,float> arrow=(x,y)=>{mark(accent,new[]{x-3,y+3,x,y,x-3,y-3});};
                Action cube=()=>{line(new[]{2f,5,8,2,14,5,14,11,8,14,2,11,2,5,8,8,14,5});line(new[]{8f,8,8,14});};
                Action page=()=>{line(new[]{3f,2,10,2,13,5,13,14,3,14,3,2});line(new[]{10f,2,10,5,13,5});};
                Action grid=()=>{rect(2,3,12,10);line(new[]{2f,7,14,7});line(new[]{2f,10,14,10});line(new[]{6f,3,6,13});};
                Action refresh=()=>{line(new[]{3f,6,5,3,10,3,13,6});arrow(13,6);line(new[]{13f,10,11,13,6,13,3,10});mark(accent,new[]{6f,7,3,10,6,13});};
                Action weld=()=>{line(new[]{2f,13,14,13,14,3});mark(accent,new[]{7f,13,14,6,14,13,7,13});};
                Action eye=()=>{line(new[]{2f,8,5,5,8,4,11,5,14,8,11,11,8,12,5,11,2,8});ellipse(6,6,4,4);};
                switch(command)
                {
                    case "NACONSTRUCTOR": rect(2,2,4,3);rect(9,6,5,3);rect(9,11,5,3);line(new[]{4f,5,4,12,9,12});line(new[]{4f,7,9,7});break;
                    case "NANEW": cube();plus(12,3);break;
                    case "NAFAMILY": rect(2,5,12,8);line(new[]{2f,5,2,3,7,3,9,5});arrow(12,9);break;
                    case "NAACTIVEPICK": line(new[]{3f,2,3,13,6,10,9,14,11,13,8,9,13,9,3,2});break;
                    case "NAFAMILYSAVE": rect(2,2,12,12);rect(5,2,6,4);rect(5,9,6,5);break;
                    case "NANODERENAME": rect(2,4,10,8);mark(accent,new[]{7f,10,13,3,14,4,8,11,7,10});break;
                    case "NAMOVENODE": line(new[]{2f,8,14,8});line(new[]{8f,2,8,14});line(new[]{5f,5,8,2,11,5});line(new[]{5f,11,8,14,11,11});line(new[]{5f,5,2,8,5,11});line(new[]{11f,5,14,8,11,11});break;
                    case "NANODESELECT": cube();mark(accent,new[]{1f,4,1,1,4,1});mark(accent,new[]{12f,15,15,15,15,12});break;
                    case "NAPIPE": ellipse(2,2,12,12);ellipse(5,5,6,6);break;
                    case "NAPLATE": line(new[]{2f,5,10,2,14,6,6,9,2,5,2,8,6,12,14,9,14,6});line(new[]{6f,9,6,12});break;
                    case "NAPOLYPLATE": line(new[]{2f,13,2,5,6,2,13,4,14,11,8,14,2,13});ellipse(6,6,4,4);break;
                    case "NACURVED": g.DrawArc(halo,1,3,14,12,190,160);g.DrawArc(ink,1,3,14,12,190,160);g.DrawArc(halo,4,6,8,7,190,160);g.DrawArc(ink,4,6,8,7,190,160);line(new[]{1.1f,8,4,9});line(new[]{12f,9,14.9f,8});break;
                    case "NABEAM": line(new[]{2f,2,14,2,14,5,10,5,10,11,14,11,14,14,2,14,2,11,6,11,6,5,2,5,2,2});break;
                    case "NAREBAR": line(new[]{3f,13,3,5,5,3,11,3,13,5,13,8});mark(accent,new[]{2f,9,4,9});mark(accent,new[]{2f,12,4,12});break;
                    case "NAEDIT": page();mark(accent,new[]{7f,12,13,6,14,7,8,13,7,12});break;
                    case "NACOPY": rect(2,2,8,8);rect(6,6,8,8);break;
                    case "NAARRAY": for(int i=0;i<3;i++)for(int j=0;j<2;j++)rect(2+5*i,3+7*j,3,4);break;
                    case "NADETACH": rect(2,4,5,8);rect(10,4,4,8);arrow(12,8);break;
                    case "NADELETE": rect(4,5,8,9);line(new[]{2f,4,14,4});line(new[]{6f,4,6,2,10,2,10,4});cross(8,9);break;
                    case "NATRIM": rect(2,4,12,8);mark(warn,new[]{5f,14,11,2});break;
                    case "NAPLATECORNER": line(new[]{2f,2,10,2,14,6,14,14,2,14,2,2});mark(accent,new[]{10f,2,14,6});break;
                    case "NABEAMNOTCH": line(new[]{2f,2,14,2,14,5,9,5,9,11,11,11,11,14,2,14,2,11,6,11,6,5,2,5,2,2});mark(warn,new[]{11f,11,14,11,14,14});break;
                    case "NAPARAMS": line(new[]{2f,4,14,4});line(new[]{2f,8,14,8});line(new[]{2f,12,14,12});rect(4,2,3,4);rect(9,6,3,4);rect(6,10,3,4);break;
                    case "NASOLVE": line(new[]{12f,2,7,2,7,13,3,14});line(new[]{4f,6,11,6});mark(accent,new[]{11f,9,13,11,15,8});break;
                    case "NAVIEW": eye();break;
                    case "NASECTION": rect(3,3,10,10);mark(accent,new[]{2f,8,14,8});line(new[]{4f,4,7,7});line(new[]{8f,4,12,8});break;
                    case "NACROSS": rect(3,3,10,10);line(new[]{3f,7,7,3});line(new[]{3f,12,12,3});line(new[]{7f,13,13,7});break;
                    case "NAEDITVIEW": eye();mark(accent,new[]{8f,14,14,8});break;
                    case "NAUPDATEVIEW": refresh();break;
                    case "NAUPDATEVIEWS": refresh();rect(6,6,4,4);break;
                    case "NALINEEDIT": line(new[]{2f,4,14,4});line(new[]{2f,8,5,8});line(new[]{7f,8,10,8});line(new[]{12f,8,14,8});mark(accent,new[]{4f,14,12,10});break;
                    case "NAWELD": weld();break;
                    case "NAWELDEDIT": weld();plus(5,5);break;
                    case "NAWELDRESET": weld();cross(11,5);break;
                    case "NAANNORESET": page();cross(12,10);break;
                    case "NAWELDSECTION": rect(2,2,11,11);mark(accent,new[]{7f,13,13,7,13,13,7,13});break;
                    case "NALINERESET": line(new[]{2f,4,14,4});line(new[]{2f,8,14,8});cross(11,12);break;
                    case "NADIM": line(new[]{3f,3,3,13});line(new[]{13f,3,13,13});line(new[]{2f,6,14,6});line(new[]{5f,4,2,7});line(new[]{14f,4,11,7});break;
                    case "NAPOS": line(new[]{2f,13,8,6,14,6});line(new[]{2f,13,3,9,6,12,2,13});ellipse(9,2,4,4);break;
                    case "NAWELDLEADER": line(new[]{2f,13,8,6,14,6});mark(accent,new[]{9f,6,12,3,12,6});break;
                    case "NAAXIS": line(new[]{8f,1,8,5});line(new[]{8f,7,8,9});line(new[]{8f,11,8,15});line(new[]{1f,8,5,8});line(new[]{7f,8,9,8});line(new[]{11f,8,15,8});break;
                    case "NASECTIONMARK": line(new[]{3f,2,3,14});line(new[]{13f,2,13,14});mark(accent,new[]{3f,3,7,3,5,1});mark(accent,new[]{13f,13,9,13,11,15});break;
                    case "NAANNOEDIT": line(new[]{2f,12,8,5,14,5});plus(12,10);break;
                    case "NAANNOLINKS": ellipse(2,4,7,5);ellipse(7,8,7,5);line(new[]{5f,7,11,10});break;
                    case "NAANNODELETE": line(new[]{2f,12,8,5,14,5});cross(12,11);break;
                    case "NASHEET": page();rect(5,6,5,5);break;
                    case "NASHEETSPEC": page();line(new[]{5f,8,11,8});line(new[]{5f,11,11,11});line(new[]{8f,6,8,13});break;
                    case "NASHEETRENUMBER": page();line(new[]{5f,7,11,7});line(new[]{5f,10,11,10});arrow(12,13);break;
                    case "NASPEC": grid();break;
                    case "NAVRS": grid();mark(accent,new[]{8f,3,11,3,9,6,11,9,8,9});break;
                    case "NAUPDATETABLES": grid();mark(accent,new[]{10f,11,13,14,15,11});break;
                    case "NAEXPORTCSV": grid();arrow(14,8);break;
                    case "NPROJECT2": rect(2,5,12,9);line(new[]{2f,5,2,2,7,2,9,5});rect(5,8,6,3);break;
                    case "NAPROJIMPORT": rect(2,5,12,9);mark(accent,new[]{8f,1,8,10,5,7});mark(accent,new[]{8f,10,11,7});break;
                    case "NAPROJVRS": grid();plus(13,3);break;
                    case "NAPROJUPDATE": refresh();plus(8,8);break;
                    default: throw new ArgumentException("No icon for "+command);
                }
            }
            return bmp;
        }
    }
}
