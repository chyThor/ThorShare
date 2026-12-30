// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using Microsoft.Win32;
using System;
using System.Drawing;
using System.Windows.Forms;

partial class Desk {
    static bool dark;
    static Color Skin(int light,int night)=>C(dark?night:light);
    static Color Ink=>Skin(0x172036,0xf3f5fa);
    static Color Sub=>Skin(0x5e697d,0xadb6c7);
    static Color Blue=>Skin(0x1061ed,0x7ab2ff);
    static Color Mist=>Skin(0xe6efff,0x253e62);
    static Color Paper=>Skin(0xffffff,0x2a2f38);
    static Color Primary=>Skin(0x0960ef,0x1469ef);
    static Color Hover=>Skin(0xf6faff,0x343b47);
    static Color Muted=>Skin(0xe9eef6,0x404652);
    static Color Warning=>Skin(0x9b5207,0xffbd80);
    static bool IsNight(){
        try{return (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;}
        catch{return false;}
    }
    void Theme(bool night){
        dark=night;
        editor.BackColor=Paper;editor.ForeColor=Ink;
        BackColor=Skin(0xeaf1fc,0x1d222b);
        Invalidate();
    }
    void PreferenceChanged(object s,UserPreferenceChangedEventArgs e){Post(()=>Theme(IsNight()));}
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if((m.Msg==0x001A||m.Msg==0x031A)&&!exiting)Post(()=>Theme(IsNight()));
    }
}
