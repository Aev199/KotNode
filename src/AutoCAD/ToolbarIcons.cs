using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace KotNode.AutoCAD
{
    // Solid CAD Minimal. Geometry is authored on the native 16px grid.
    // Only filled silhouettes and at most two semantic colors per command.
    // One palette is shared by both classic AutoCAD themes; no halo or outline.
    internal static class ToolbarIcons
    {
        internal static readonly string[] Commands={
            "NACONSTRUCTOR",
            "NANEW",
            "NAFAMILY",
            "NAACTIVEPICK",
            "NAFAMILYSAVE",
            "NANODERENAME",
            "NANODESETTINGS",
            "NAMOVENODE",
            "NANODESELECT",
            "NAPIPE",
            "NAPLATE",
            "NAPOLYPLATE",
            "NACURVED",
            "NABEAM",
            "NAREBAR",
            "NAEDIT",
            "NACOPY",
            "NAARRAY",
            "NADETACH",
            "NADELETE",
            "NATRIM",
            "NAPLATEFIT",
            "NAPLATECORNER",
            "NABEAMNOTCH",
            "NAPARAMS",
            "NAARRAYEXCLUDE",
            "NAARRAYITEMS",
            "NASOLVE",
            "NAVIEW",
            "NASECTION",
            "NACROSS",
            "NAEDITVIEW",
            "NAUPDATEVIEW",
            "NAUPDATEVIEWS",
            "NALINEEDIT",
            "NALINEFIX",
            "NAWELD",
            "NAWELDEDIT",
            "NAWELDSECTION",
            "NAWELDDELETE",
            "NAWELDGROUP",
            "NAWELDGROUPDELETE",
            "NALINERESET",
            "NAWELDRESET",
            "NACOLORS",
            "NADIM",
            "NADIMCHAIN",
            "NAANGDIM",
            "NABREAK",
            "NAPOS",
            "NACOMBLEADER",
            "NAWELDLEADER",
            "NAAXIS",
            "NASECTIONMARK",
            "NAANNOEDIT",
            "NAANNOLINKS",
            "NAANNODELETE",
            "NAANNORESET",
            "NASHEET",
            "NASHEETSPEC",
            "NASHEETVRS",
            "NASHEETDETAILS",
            "NASHEETRENUMBER",
            "NADETAILS",
            "NAUPDATETABLES",
            "NAEXPORTCSV",
            "NPROJECT2",
            "NAPROJIMPORT",
            "NAPROJVRS",
            "NAPROJUPDATE",
        };
        internal static void Save(string command,int size,string path)
        {
            using(var image=Render(command,size))image.Save(path,ImageFormat.Png);
        }
        internal static Bitmap Render(string command,int size)
        {
            if(size<=0)throw new ArgumentOutOfRangeException(nameof(size));
            if(Array.IndexOf(Commands,command)<0)throw new ArgumentException("No icon for "+command,nameof(command));
            var bmp=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            using(var g=Graphics.FromImage(bmp))
            using(var steel=new SolidBrush(Color.FromArgb(77,131,173)))
            using(var amber=new SolidBrush(Color.FromArgb(197,138,45)))
            using(var green=new SolidBrush(Color.FromArgb(41,155,114)))
            using(var red=new SolidBrush(Color.FromArgb(212,82,73)))
            {
                g.Clear(Color.Transparent);
                g.ScaleTransform(size/16f,size/16f);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                // Pixel-aligned bars must have two fully covered pixels at 16px,
                // not one opaque pixel plus translucent GDI+ antialiased edges.
                void R(Brush b,float x,float y,float w,float h)
                {
                    var smoothing=g.SmoothingMode;
                    g.SmoothingMode=SmoothingMode.None;
                    try{g.FillRectangle(b,x,y,w,h);}
                    finally{g.SmoothingMode=smoothing;}
                }
                void P(Brush b,params float[] coords)
                {
                    var points=new PointF[coords.Length/2];
                    for(int i=0;i<points.Length;i++)points[i]=new PointF(coords[2*i],coords[2*i+1]);
                    g.FillPolygon(b,points);
                }
                void O(Brush b,float x,float y,float w,float h,float ix,float iy,float iw,float ih)
                {
                    using(var path=new GraphicsPath(FillMode.Alternate))
                    {
                        path.AddEllipse(x,y,w,h);path.AddEllipse(ix,iy,iw,ih);
                        g.FillPath(b,path);
                    }
                }
                switch(command)
                {
                    case "NACONSTRUCTOR":
                        R(steel,1,1,5,4); R(steel,10,6,5,4); R(steel,10,12,5,3); R(steel,2,6,2,8); R(steel,4,7,5,2); R(steel,4,12,5,2); break;
                    case "NANEW":
                        P(steel,1,5,6,2,11,5,6,8); P(steel,1,7,5,10,5,15,1,12); P(steel,7,10,11,7,11,12,7,15); R(green,12,0,2,6); R(green,10,2,6,2); break;
                    case "NAFAMILY":
                        P(steel,1,3,6,3,8,5,11,5,11,14,1,14); P(green,8,9,12,9,12,7,16,11,12,15,12,13,8,13); break;
                    case "NAACTIVEPICK":
                        P(steel,2,1,2,14,6,10,9,15,12,13,9,8,15,8); break;
                    case "NAFAMILYSAVE":
                        P(steel,1,1,12,1,15,4,15,15,1,15); R(amber,4,2,7,4); R(amber,4,9,8,4); break;
                    case "NANODERENAME":
                        R(steel,1,4,9,2); R(steel,1,8,6,2); R(steel,1,12,8,2); P(amber,8,6,13,1,15,3,10,8,8,8); break;
                    case "NAMOVENODE":
                        P(steel,8,0,12,5,9,5,9,7,11,7,11,4,16,8,11,12,11,9,9,9,9,11,12,11,8,16,4,11,7,11,7,9,5,9,5,12,0,8,5,4,5,7,7,7,7,5,4,5); break;
                    case "NANODESELECT":
                        R(steel,4,4,8,8); P(green,0,0,6,0,6,2,2,2,2,6,0,6); P(green,10,0,16,0,16,6,14,6,14,2,10,2); P(green,0,10,2,10,2,14,6,14,6,16,0,16); P(green,14,10,16,10,16,16,10,16,10,14,14,14); break;
                    case "NAPIPE":
                        O(steel,1,1,14,14,4,4,8,8); break;
                    case "NAPLATE":
                        P(steel,1,5,15,2,15,11,1,14); break;
                    case "NAPOLYPLATE":
                        P(steel,1,5,6,1,12,1,15,6,15,12,7,15,1,11); break;
                    case "NACURVED":
                        P(steel,1,13,1,9,3,5,6,3,10,3,13,5,15,9,15,13,12,13,12,10,10,7,8,6,6,7,4,10,4,13); break;
                    case "NABEAM":
                        P(steel,1,1,15,1,15,4,10,4,10,12,15,12,15,15,1,15,1,12,6,12,6,4,1,4); break;
                    case "NAREBAR":
                        P(steel,2,15,2,5,3,2,6,1,15,1,15,4,7,4,5,6,5,15); R(steel,1,7,5,2); R(steel,1,12,5,2); R(steel,9,0,2,5); R(steel,13,0,2,5); break;
                    case "NAEDIT":
                        R(steel,1,1,9,3); R(steel,1,6,6,2); R(steel,1,10,6,2); R(steel,1,14,9,2); P(amber,8,11,13,6,15,8,10,13,8,13); break;
                    case "NACOPY":
                        P(steel,1,1,11,1,11,4,4,4,4,11,1,11); R(steel,6,6,9,9); break;
                    case "NAARRAY":
                        R(steel,1,2,3,12); R(steel,6,2,4,12); R(steel,12,2,3,12); break;
                    case "NADETACH":
                        R(steel,1,4,5,8); R(green,11,4,4,8); P(green,6,7,8,7,8,5,11,8,8,11,8,9,6,9); break;
                    case "NADELETE":
                        P(red,3,5,13,5,12,15,4,15); R(red,1,2,14,2); R(red,6,0,4,2); break;
                    case "NATRIM":
                        P(steel,1,4,11,4,6,13,1,13); P(amber,13,1,15,2,7,15,5,14); break;
                    case "NAPLATEFIT":
                        R(steel,0,1,2,14); P(steel,14,0,16,0,16,16,14,16); P(green,3,10,13,4,13,12,3,12); break;
                    case "NAPLATECORNER":
                        P(steel,1,1,9,1,15,7,15,15,1,15); P(amber,11,1,15,1,15,5); break;
                    case "NABEAMNOTCH":
                        P(steel,1,1,15,1,15,4,10,4,10,12,12,12,12,15,1,15,1,12,6,12,6,4,1,4); R(amber,13,12,2,3); break;
                    case "NAPARAMS":
                        P(steel,1,12,4,12,4,5,2,5,2,3,4,3,5,0,9,0,9,2,7,2,6,3,10,3,10,5,6,5,6,12,4,15,1,15); P(amber,9,7,11,7,13,10,15,7,16,8,14,11,16,14,14,15,12,12,10,15,8,14,11,11); break;
                    case "NAARRAYEXCLUDE":
                        R(steel,1,2,3,12); R(steel,12,2,3,12); R(red,6,7,4,2); break;
                    case "NAARRAYITEMS":
                        R(steel,1,2,3,12); R(steel,12,2,3,12); R(green,6,7,4,2); R(green,7,5,2,6); break;
                    case "NASOLVE":
                        R(steel,1,1,9,3); R(steel,1,6,3,3); R(steel,6,6,4,3); R(steel,1,11,3,4); P(green,6,11,8,9,11,12,15,6,16,8,11,15); break;
                    case "NAVIEW":
                        R(steel,1,3,5,10); P(green,6,7,10,7,10,4,15,8,10,12,10,9,6,9); break;
                    case "NASECTION":
                        R(steel,1,3,5,11); R(steel,10,3,5,11); R(amber,7,1,2,14); break;
                    case "NACROSS":
                        P(steel,1,1,5,1,1,5); P(steel,1,8,8,1,12,1,1,12); P(steel,2,15,15,2,15,6,6,15); P(steel,9,15,15,9,15,13,13,15); break;
                    case "NAEDITVIEW":
                        R(steel,1,2,9,10); P(amber,8,13,13,8,15,10,10,15,8,15); break;
                    case "NAUPDATEVIEW":
                        P(green,2,7,2,4,5,1,11,1,11,0,15,4,11,8,11,6,6,6,5,7); P(green,14,9,14,12,11,15,5,15,5,16,1,12,5,8,5,10,10,10,11,9); break;
                    case "NAUPDATEVIEWS":
                        R(steel,1,1,9,2); R(steel,1,4,9,2); R(steel,1,7,9,2); P(green,10,7,14,7,14,5,16,9,14,12,14,10,12,10,12,14,5,14,5,16,1,12,5,9,5,11,10,11); break;
                    case "NALINEEDIT":
                        R(steel,1,3,14,2); R(steel,1,8,4,2); R(steel,7,8,4,2); R(steel,13,8,2,2); P(amber,8,14,13,9,15,11,10,16,8,16); break;
                    case "NALINEFIX":
                        R(steel,1,7,14,2); R(green,1,2,2,12); R(green,13,2,2,12); P(green,5,12,7,10,9,12,13,7,15,9,9,15); break;
                    case "NAWELD":
                        R(steel,1,12,14,3); R(steel,12,1,3,11); P(amber,4,12,12,4,12,12); break;
                    case "NAWELDEDIT":
                        R(steel,1,12,13,3); R(steel,11,5,3,7); P(amber,5,12,11,6,11,12); P(amber,1,6,6,1,8,3,3,8,1,8); break;
                    case "NAWELDSECTION":
                        R(steel,1,1,5,10); R(steel,1,12,14,3); P(amber,6,3,14,11,6,11); break;
                    case "NALINERESET":
                        R(steel,1,3,14,2); R(steel,1,8,4,2); R(steel,7,8,4,2); R(steel,13,8,2,2); P(red,9,10,10,9,12,11,14,9,15,10,13,12,15,14,14,15,12,13,10,15,9,14,11,12); break;
                    case "NAWELDRESET":
                        R(steel,1,12,13,3); R(steel,11,5,3,7); P(steel,5,12,11,6,11,12); P(red,1,2,2,1,4,3,6,1,7,2,5,4,7,6,6,7,4,5,2,7,1,6,3,4); break;
                    case "NAWELDDELETE":
                        R(steel,1,4,3,8); R(steel,6,4,3,8); P(red,10,8,12,6,15,9,16,8,16,12,14,12,12,10,10,12,8,10); break;
                    case "NAWELDGROUP":
                        R(steel,2,3,2,8); R(steel,6,3,2,8); R(steel,10,3,2,8); R(green,1,13,13,2); R(green,1,10,2,5); R(green,12,10,2,5); break;
                    case "NAWELDGROUPDELETE":
                        R(steel,1,2,2,8); R(steel,5,2,2,8); R(steel,9,2,2,8); R(red,1,12,14,3); break;
                    case "NAANGDIM":
                        R(steel,1,2,2,13); P(steel,2,13,13,2,15,4,4,15); R(amber,5,6,2,5); R(amber,7,9,3,2); break;
                    case "NABREAK":
                        R(steel,1,1,2,14); R(steel,13,1,2,14); P(amber,2,5,6,3,10,9,14,7,14,10,9,12,5,6,2,8); break;
                    case "NACOLORS":
                        R(steel,1,2,6,5); R(amber,9,2,6,5); R(amber,1,9,6,5); R(steel,9,9,6,5); break;
                    case "NADIMCHAIN":
                        R(steel,1,7,14,2); R(amber,1,4,2,8); R(amber,7,4,2,8); R(amber,13,4,2,8); break;
                    case "NACOMBLEADER":
                        R(steel,1,4,14,2); P(amber,2,14,6,6,8,6,4,14); P(amber,9,14,13,6,15,6,11,14); break;
                    case "NANODESETTINGS":
                        R(steel,1,3,14,2); R(steel,1,11,14,2); R(amber,4,1,3,6); R(amber,10,9,3,6); break;
                    case "NADIM":
                        R(steel,1,1,2,14); R(steel,13,1,2,14); P(steel,3,8,7,5,7,7,9,7,9,5,13,8,9,11,9,9,7,9,7,11); break;
                    case "NAPOS":
                        P(steel,1,15,2,9,4,11,8,7,15,7,15,9,9,9,6,13,8,15); P(amber,10,1,13,1,13,5,11,5,11,3,10,3); break;
                    case "NAWELDLEADER":
                        P(steel,1,15,2,9,4,11,8,7,15,7,15,9,9,9,6,13,8,15); P(amber,9,7,15,1,15,7); break;
                    case "NAAXIS":
                        R(steel,7,0,2,5); R(steel,7,7,2,2); R(steel,7,11,2,5); R(steel,0,7,5,2); R(steel,11,7,5,2); break;
                    case "NASECTIONMARK":
                        R(steel,3,1,2,5); R(steel,3,10,2,5); P(amber,5,1,11,4,5,7); P(amber,5,9,11,12,5,15); break;
                    case "NAANNOEDIT":
                        P(steel,1,15,2,9,4,11,8,7,15,7,15,9,9,9,6,13,8,15); P(amber,8,5,13,0,15,2,10,7,8,7); break;
                    case "NAANNOLINKS":
                        O(steel,1,2,9,8,3,4,5,4); O(steel,6,6,9,8,8,8,5,4); break;
                    case "NAANNODELETE":
                        P(steel,1,15,2,9,4,11,8,7,15,7,15,9,9,9,6,13,8,15); P(red,9,1,10,0,12,2,14,0,15,1,13,3,15,5,14,6,12,4,10,6,9,5,11,3); break;
                    case "NAANNORESET":
                        R(steel,1,2,9,2); R(steel,1,6,7,2); R(steel,1,10,5,2); P(red,9,9,10,8,12,10,14,8,15,9,13,11,15,13,14,14,12,12,10,14,9,13,11,11); break;
                    case "NASHEET":
                        P(steel,2,1,10,1,14,5,14,15,2,15); R(amber,5,6,6,4); break;
                    case "NASHEETSPEC":
                        P(steel,2,1,10,1,14,5,14,15,2,15); R(amber,5,6,6,2); R(amber,5,9,6,2); R(amber,5,12,6,2); break;
                    case "NASHEETRENUMBER":
                        P(steel,2,1,10,1,14,5,14,15,2,15); P(amber,4,6,8,6,8,8,4,8); P(amber,4,10,9,10,9,12,4,12); P(amber,12,7,15,11,13,11,13,15,11,15,11,11,9,11); break;
                    case "NADETAILS":
                        R(steel,1,1,6,6); R(steel,9,1,6,6); P(green,1,15,1,10,7,9,7,15); R(steel,9,9,6,6); break;
                    case "NASHEETDETAILS":
                        P(steel,1,1,15,1,15,15,1,15); R(steel,2,5,13,1); R(steel,6,5,1,10); P(green,8,12,8,8,13,7,13,12); break;
                    case "NASHEETVRS":
                        R(steel,1,2,14,3); R(steel,1,6,5,3); R(steel,1,10,5,4); P(amber,8,6,15,6,15,8,11,8,13,10,11,12,15,12,15,14,8,14,8,12,10,10,8,8); break;
                    case "NAUPDATETABLES":
                        R(steel,1,3,9,2); R(steel,1,6,3,3); R(steel,5,6,5,3); R(steel,1,10,3,3); R(steel,5,10,5,3); P(green,11,6,15,6,15,10,13,10,13,12,15,12,11,16,7,12,9,12,9,9,11,9); break;
                    case "NAEXPORTCSV":
                        R(steel,1,3,9,2); R(steel,1,6,3,3); R(steel,5,6,5,3); R(steel,1,10,3,3); R(steel,5,10,5,3); P(green,8,8,12,8,12,6,16,10,12,14,12,12,8,12); break;
                    case "NPROJECT2":
                        P(steel,1,3,6,3,8,5,15,5,15,14,1,14); R(amber,4,8,8,4); break;
                    case "NAPROJIMPORT":
                        P(steel,1,5,6,5,8,7,15,7,15,15,1,15); P(green,7,0,9,0,9,7,12,7,8,12,4,7,7,7); break;
                    case "NAPROJVRS":
                        R(steel,1,3,9,2); R(steel,1,6,3,3); R(steel,5,6,5,3); R(steel,1,10,3,3); R(steel,5,10,5,3); P(amber,10,2,15,2,15,4,12,4,14,7,12,10,15,10,15,12,10,12,10,10,12,7,10,4); break;
                    case "NAPROJUPDATE":
                        P(steel,1,5,6,5,8,7,10,7,10,14,1,14); P(green,10,2,13,2,15,4,15,7,16,7,13,10,10,7,11,7,11,5,8,5); P(green,15,10,15,13,12,15,9,15,9,16,6,13,9,10,9,12,12,12,13,10); break;
                    default: throw new ArgumentException("No icon for "+command);
                }
            }
            return bmp;
        }
    }
}
