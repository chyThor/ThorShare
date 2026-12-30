// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Drawing;
using System.Drawing.Drawing2D;

// All coordinates use the same 24-unit grid as the panel's line icons.
// Two concentric pairs with round caps, and a single disk at the centre.
internal static class ShareMark {
    internal static void Draw(Graphics g,float x,float y,float size,Color color,bool small=false){
        var saved=g.Save();
        try{
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.TranslateTransform(x+size/2f,y+size/2f);
            g.ScaleTransform(size/24f,size/24f);
            using(var brush=new SolidBrush(color))
            using(var pen=new Pen(brush,small?2.35f:2.20f){StartCap=LineCap.Round,EndCap=LineCap.Round}){
                float dot=small?2.30f:2.38f;
                g.FillEllipse(brush,-dot,-dot,2*dot,2*dot);
                void Pair(float r,float angle){
                    g.DrawArc(pen,-r,-r,2*r,2*r,-angle,2*angle);
                    g.DrawArc(pen,-r,-r,2*r,2*r,180-angle,2*angle);
                }
                Pair(6.10f,56.7f);
                Pair(10.72f,49.7f);
            }
        }finally{g.Restore(saved);}
    }
}
