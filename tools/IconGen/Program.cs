using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../IMGViewer/FormatIcons"));
void Make(string name,Color sky,Color hill,Color sun){using var b=new Bitmap(256,256,PixelFormat.Format32bppArgb);using var g=Graphics.FromImage(b);g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(sky);using(var s=new SolidBrush(sun))g.FillEllipse(s,150,28,55,55);using(var h=new SolidBrush(hill)){g.FillPolygon(h,new[]{new Point(0,190),new Point(65,105),new Point(125,170),new Point(185,95),new Point(256,180),new Point(256,256),new Point(0,256)});}using var p=new Pen(Color.White,6);g.DrawRectangle(p,3,3,250,250);using var i=Icon.FromHandle(b.GetHicon());using var f=File.Create(Path.Combine(root,name+".ico"));i.Save(f);}
Make("JPEG",Color.FromArgb(92,180,235),Color.FromArgb(30,110,150),Color.Gold);Make("PNG",Color.FromArgb(110,205,145),Color.FromArgb(30,125,80),Color.Yellow);Make("WEBP",Color.FromArgb(175,125,225),Color.FromArgb(85,45,145),Color.Orange);Make("SVG",Color.FromArgb(235,120,185),Color.FromArgb(145,45,110),Color.Yellow);Make("BMP",Color.FromArgb(245,170,80),Color.FromArgb(170,75,35),Color.LightYellow);
