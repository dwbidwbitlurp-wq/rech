// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;

namespace Rech {
// No Hotkeys instance, Windows calls, real timer, or synthetic keyboard input.
internal static class ShortcutTest {
    const int Caps=20, Esc=27, Space=32, F8=119, F9=120, Ctrl=17, Left=162, Right=163;
    static readonly int[] triggers={Caps,F8,F9,F8,Space};
    static readonly int[] modifiers={Ctrl,16,18,91,92};
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    sealed class Rig {
        public readonly ShortcutState Keys;
        public readonly HashSet<int> Held=new HashSet<int>();
        public readonly List<int> Events=new List<int>();
        public int Taps;
        public bool Timer;
        public Rig(){
            Keys=new ShortcutState(Held.Contains,Events.Add,delegate(bool on){Timer=on;},delegate{Taps++;});
        }
        public void Down(int key,bool claim){Check(Keys.Key(key,false)==claim,"unexpected down: "+key);}
        public void Up(int key,bool claim){Check(Keys.Key(key,true)==claim,"unexpected up: "+key);}
        public void Expect(params int[] events){
            Check(Events.Count==events.Length,"event count");
            for(int i=0;i<events.Length;i++)Check(Events[i]==events[i],"event order");
        }
    }
    static void Matrix(){
        // Every virtual key, all Shift/Ctrl/Alt/Win combinations, including AltGr.
        for(int i=0;i<triggers.Length;i++)for(int mask=0;mask<32;mask++){
            var r=new Rig();r.Keys.Shortcut=i;
            for(int bit=0;bit<modifiers.Length;bit++)if((mask&(1<<bit))!=0)r.Held.Add(modifiers[bit]);
            for(int key=1;key<=255;key++){
                bool history=key==Caps && mask==1;
                bool record=key==triggers[i] && mask==(i>=3?1:0);
                bool consume=history||record;
                r.Down(key,consume);r.Down(key,consume);
                Check(r.Timer==record && r.Keys.Down==record,"only dictation arms");
                r.Up(key,consume);
                if(history)r.Expect(ShortcutState.History);else r.Expect();
                Check(!r.Timer && !r.Keys.Down && r.Taps==(record && key==Caps?1:0),"short tap");
                r.Events.Clear();r.Taps=0;
            }
        }
    }
    static void Holds(){
        for(int i=0;i<triggers.Length;i++){
            var r=new Rig();r.Keys.Shortcut=i;
            int key=triggers[i];
            if(i>=3){r.Down(Left,false);r.Held.Add(Ctrl);}
            r.Down(key,true);r.Down(key,true);r.Expect();
            r.Keys.Arm();r.Keys.Arm();r.Down(key,true);
            r.Expect(ShortcutState.Press);
            Check(r.Keys.Down && r.Keys.Stroke==1 && !r.Timer,"one press per hold");
            r.Down(65,false);r.Up(65,false);r.Up(key,true);
            if(i>=3)r.Up(Left,false);
            r.Expect(ShortcutState.Press,ShortcutState.Release);
            Check(!r.Keys.Down && r.Taps==0,"release without tap");
        }
    }
    static void CtrlFirst(){
        var r=new Rig();r.Keys.Shortcut=4;r.Held.Add(Ctrl);
        r.Down(Space,true);r.Up(Left,false);r.Held.Clear();r.Keys.Arm();
        r.Down(Space,true);r.Up(Space,true);r.Expect();
        Check(!r.Keys.Down && !r.Timer,"Ctrl up before timer");
        r.Held.Add(Ctrl);r.Held.Add(Right);r.Down(Space,true);r.Keys.Arm();
        r.Up(Left,false);Check(r.Keys.Down,"second Ctrl held");
        r.Up(Right,false);r.Held.Clear();
        Check(!r.Keys.Down,"last Ctrl released");
        r.Down(Space,true);r.Up(Space,true);
        r.Expect(ShortcutState.Press,ShortcutState.Release);
        r.Down(Space,false);r.Up(Space,false);
    }
    static void Transitions(){
        var r=new Rig();Check(r.Keys.Shortcut==0,"Caps default");
        r.Down(Caps,true);r.Held.Add(Ctrl);r.Up(Caps,true);
        Check(r.Taps==0,"no synthetic Caps with modifier");
        r.Down(Caps,true);r.Held.Clear();r.Down(Caps,true);r.Up(Caps,true);
        r.Expect(ShortcutState.History);r.Events.Clear();
        r.Keys.Paused=true;r.Down(Caps,false);r.Keys.Paused=false;
        r.Down(Caps,false);r.Up(Caps,false);
        r.Keys.Shortcut=4;r.Down(Space,false);r.Held.Add(Ctrl);
        r.Down(Space,false);r.Up(Space,false);r.Expect();
        r.Keys.Paused=true;r.Down(Caps,false);r.Up(Caps,false);
        r.Down(Space,false);r.Up(Space,false);r.Keys.Paused=false;
        r.Down(Space,true);r.Keys.Shortcut=1;r.Held.Clear();
        r.Down(F8,false);r.Keys.Arm();r.Up(Space,true);r.Down(F8,false);r.Up(F8,false);
        r.Expect(ShortcutState.Press,ShortcutState.Release);
        r.Keys.Shortcut=99;Check(r.Keys.Shortcut==0,"invalid selection");
    }
    static void CancelAndNavigation(){
        var r=new Rig();r.Down(Caps,true);r.Down(Esc,true);r.Down(Esc,true);r.Up(Esc,true);
        r.Keys.Arm();r.Up(Caps,true);r.Expect(ShortcutState.Cancel);
        Check(r.Taps==0 && !r.Keys.Down && !r.Timer,"cancel before timer");
        r.Keys.Shortcut=2;r.Down(F9,true);r.Keys.Arm();r.Keys.Active=true;
        r.Down(Esc,true);r.Up(F9,true);r.Up(Esc,true);
        r.Expect(ShortcutState.Cancel,ShortcutState.Press,ShortcutState.Cancel,ShortcutState.Release);
        foreach(int key in new[]{9,13,18,91,92,164,165}){
            r.Keys.ChangedTarget=false;r.Down(key,false);r.Up(key,false);
            Check(r.Keys.ChangedTarget,"navigation still blocks insertion");
        }
    }
    static int Main(){
        try{
            Matrix();Holds();CtrlFirst();Transitions();CancelAndNavigation();
            Console.WriteLine("OK: 5 shortcuts, 32 modifier sets, 255 keys, hold/repeat/release, pause, rebind, cancel and navigation");
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
}
