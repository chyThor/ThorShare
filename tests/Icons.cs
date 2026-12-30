// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
class ExportIcon {
    static int[] sizes={16,20,24,28,32,36,40,48,64,96,128,256};
    static string[] names={"Thor","TrayOn","TrayOff","TrayOnLight","TrayOffLight"};
    static int[] ink={0xffffff,0x64bcff,0xe0e4ec,0x0868e6,0x444957};
    static Color Rgb(int v)=>Color.FromArgb(255,v>>16,(v>>8)&255,v&255);
    static Bitmap Render(int k,int size){
        int scale=size<64?12:4;
        int width=size*scale;
        bool app=k==0;
        using(var hi=new Bitmap(width,width,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(hi)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(app){
                    // Continuous corners, a cool highlight above and a darker blue lower edge.
                    using(var path=new GraphicsPath())
                    using(var ramp=new LinearGradientBrush(new Rectangle(0,0,width,width),Rgb(0x49b0ff),Rgb(0x1043e4),68f)){
                        var points=new PointF[512];
                        double r=width*(size<=24?.494:.475);
                        for(int i=0;i<points.Length;i++){
                            double t=i*2*Math.PI/points.Length;
                            double Axis(double z)=>width*.5+r*Math.Sign(z)*Math.Pow(Math.Abs(z),.49);
                            points[i]=new PointF((float)Axis(Math.Cos(t)),(float)Axis(Math.Sin(t)));
                        }
                        path.AddPolygon(points);
                        ramp.InterpolationColors=new ColorBlend{Positions=new[]{0f,.44f,1f},Colors=new[]{Rgb(0x4ab7ff),Rgb(0x147bff),Rgb(0x1945e7)}};
                        g.FillPath(ramp,path);
                    }
                }
                float w=width*(app?(size<=24?.815f:.705f):(size<=24?.98f:.94f));
                ShareMark.Draw(g,(width-w)/2,(width-w)/2,w,Rgb(ink[k]),size<=24);
            }
            var data=hi.LockBits(new Rectangle(0,0,width,width),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            var a=new byte[width*width*4];Marshal.Copy(data.Scan0,a,0,a.Length);hi.UnlockBits(data);
            var result=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            int area=scale*scale;
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                int b=0,g=0,r=0,alpha=0;
                for(int j=0;j<scale;j++)for(int i=0;i<scale;i++){
                    int q=4*((scale*y+j)*width+scale*x+i),p=a[q+3];
                    alpha+=p;b+=a[q]*p;g+=a[q+1]*p;r+=a[q+2]*p;
                }
                if(alpha>0)result.SetPixel(x,y,Color.FromArgb((alpha+area/2)/area,(r+alpha/2)/alpha,(g+alpha/2)/alpha,(b+alpha/2)/alpha));
            }
            return result;
        }
    }
    static byte[] Frame(int k,int n){
        using(var b=Render(k,n))using(var s=new MemoryStream())using(var bw=new BinaryWriter(s)){
            if(n>=64)b.Save(s,ImageFormat.Png);
            else {
                int maskStride=4*((n+31)/32);
                bw.Write(40);bw.Write(n);bw.Write(n*2);bw.Write((short)1);bw.Write((short)32);
                bw.Write(0);bw.Write(n*n*4);bw.Write(new byte[16]);
                byte[] mask=new byte[n*maskStride];
                for(int y=n-1;y>=0;y--)for(int x=0;x<n;x++){
                    var c=b.GetPixel(x,y);bw.Write(c.ToArgb());
                    if(c.A==0)mask[(n-1-y)*maskStride+x/8]|=(byte)(128>>(x%8));
                }
                bw.Write(mask);
            }
            return s.ToArray();
        }
    }
    static void Save(int k){
        var frames=sizes.Select(n=>Frame(k,n)).ToArray();
        using(var f=new BinaryWriter(File.Create("previews/"+names[k]+".ico"))){
            f.Write((short)0);f.Write((short)1);f.Write((short)sizes.Length);int off=6+16*sizes.Length;
            for(int j=0;j<frames.Length;j++){
                f.Write((byte)sizes[j]);f.Write((byte)sizes[j]);f.Write((short)0);f.Write((short)1);f.Write((short)32);
                f.Write(frames[j].Length);f.Write(off);off+=frames[j].Length;
            }
            foreach(var bytes in frames)f.Write(bytes);
        }
    }
    static void Main(){
        for(int i=0;i<names.Length;i++)Save(i);
        using(var logo=Render(0,128))logo.Save("previews/icon.png",ImageFormat.Png);
        using(var b=new Bitmap(660,206))using(var g=Graphics.FromImage(b)){
            g.Clear(Rgb(0xf3f6fb));using(var tile=Render(0,152))g.DrawImageUnscaled(tile,24,27);
            using(var brush=new SolidBrush(Rgb(0x202127)))g.FillRectangle(brush,204,0,456,103);
            using(var edge=new Pen(Color.FromArgb(48,145,153,174))){
                g.DrawLine(edge,432,20,432,83);g.DrawLine(edge,432,123,432,186);
            }
            for(int i=0;i<4;i++){
                int left=204+228*(i%2),y=51+103*(i/2);
                int[] x={59,126,167,202},n={64,32,20,16};
                for(int z=0;z<4;z++)using(var m=Render(i+1,n[z]))g.DrawImageUnscaled(m,left+x[z]-n[z]/2,y-n[z]/2);
            }
            b.Save("previews/ShareIcons.png",ImageFormat.Png);
        }
    }
}
