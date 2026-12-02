using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using KotNode.AutoCAD;

static class ToolbarIconSmoke
{
    internal static void Run()
    {
        foreach(int size in new[]{16,32})
        {
            var fingerprints=new HashSet<string>();
            foreach(var command in ToolbarIcons.Commands)
            using(var image=ToolbarIcons.Render(command,size))
            {
                if(image.Width!=size||image.Height!=size)throw new Exception(command+": size");
                int solid=0,transparent=0;
                var pixels=new byte[size*size*4];int index=0;
                for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                {
                    var c=image.GetPixel(x,y);
                    if(c.A>=220)solid++;
                    if(c.A==0)transparent++;
                    pixels[index++]=c.A;pixels[index++]=c.R;pixels[index++]=c.G;pixels[index++]=c.B;
                }
                if(solid<size*size/12||transparent<size*size/20)
                    throw new Exception(command+" at "+size+"px: insufficient silhouette or transparency (solid="+solid+", transparent="+transparent+")");
                if(command=="NAAXIS")
                {
                    int scale=size/16;
                    // The two-pixel-wide dash must be fully opaque, with an
                    // empty two-pixel gap. Test every pixel at both sizes.
                    for(int y=0;y<5*scale;y++)
                        for(int x=7*scale;x<9*scale;x++)
                            if(image.GetPixel(x,y).A!=255)
                                throw new Exception(command+" at "+size+"px: softened axis stroke");
                    for(int y=5*scale;y<7*scale;y++)
                        for(int x=7*scale;x<9*scale;x++)
                            if(image.GetPixel(x,y).A!=0)
                                throw new Exception(command+" at "+size+"px: axis gap filled");
                }
                if(!fingerprints.Add(Convert.ToBase64String(pixels)))
                    throw new Exception(command+": duplicate icon");
            }
            Console.WriteLine("PASS toolbar icons: "+fingerprints.Count+" distinct images at "+size+"px");
        }
        // Optional contact sheet of the actual GDI+ output for review.
        string output=Environment.GetEnvironmentVariable("KNOT_ICON_PREVIEW");
        if(string.IsNullOrWhiteSpace(output))return;
        int columns=7,cellWidth=112,cellHeight=62;
        int rows=(ToolbarIcons.Commands.Length+columns-1)/columns;
        using(var sheet=new Bitmap(columns*cellWidth,rows*cellHeight))
        using(var g=Graphics.FromImage(sheet))
        using(var dark=new SolidBrush(Color.FromArgb(54,59,67)))
        using(var light=new SolidBrush(Color.FromArgb(237,237,237)))
        using(var font=new Font("Segoe UI",7f))
        {
            g.Clear(Color.White);
            for(int i=0;i<ToolbarIcons.Commands.Length;i++)
            {
                int x=(i%columns)*cellWidth,y=(i/columns)*cellHeight;
                string command=ToolbarIcons.Commands[i];
                g.FillRectangle(light,x+3,y+4,22,24);
                g.FillRectangle(dark,x+29,y+4,22,24);
                using(var small=ToolbarIcons.Render(command,16))
                using(var large=ToolbarIcons.Render(command,32))
                {
                    g.DrawImageUnscaled(small,x+6,y+8);
                    g.DrawImageUnscaled(small,x+32,y+8);
                    g.DrawImageUnscaled(large,x+60,y);
                }
                g.DrawString(command,font,Brushes.Black,x+2,y+37);
            }
            sheet.Save(output,ImageFormat.Png);
        }
    }
}
