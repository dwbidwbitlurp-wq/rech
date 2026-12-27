// SPDX-License-Identifier: GPL-3.0-or-later
using System;

namespace Rech {
// Runs on the hook thread. Only the volatile settings/status cross to the UI.
internal sealed class ShortcutState {
    public const int Press=1,Release=2,Cancel=3,History=4;
    const int Ctrl=17, Caps=20, Esc=27, Space=32, F8=119, F9=120, LeftCtrl=162, RightCtrl=163;
    readonly Func<int,bool> held;
    readonly Action<int> post;
    readonly Action<bool> timer;
    readonly Action tap;
    public volatile bool Down,Active,Paused,ChangedTarget;
    public volatile int Stroke;
    volatile int shortcut;
    // Settings order: Caps Lock, F8, F9, Ctrl+F8, Ctrl+Space.
    static readonly int[] Triggers={Caps,F8,F9,F8,Space};
    public int Shortcut {get{return shortcut;}set{shortcut=value>=0 && value<Triggers.Length?value:0;}}

    // Remember forwarded downs too: a modifier, pause or binding change during
    // auto-repeat must not steal an already forwarded key (especially Space).
    readonly bool[] forwarded=new bool[F9+1];
    int captured;
    bool needsCtrl,started,history,escape;

    public ShortcutState(Func<int,bool> held,Action<int> post,Action<bool> timer,Action tap){
        this.held=held;this.post=post;this.timer=timer;this.tap=tap;
    }
    public void Arm(){
        timer(false);
        if(!Down || Paused || started)return;
        started=true;post(Press);
    }
    bool OtherModifier(){return held(16)||held(18)||held(91)||held(92);}
    void Finish(){
        timer(false);
        bool toggle=captured==Caps && Down && !started && !Paused && !OtherModifier() && !held(Ctrl);
        Down=false;needsCtrl=false;
        if(started)post(Release);else if(toggle)tap();
        started=false;
    }
    bool Candidate(int key,bool up){
        if(key==captured){
            if(up){Finish();captured=0;}
            return true;
        }
        if(key==Caps && history){
            if(up)history=false;
            return true;
        }
        if(up){forwarded[key]=false;return false;}
        if(forwarded[key])return false;
        int choice=Shortcut;
        bool trigger=captured==0 && key==Triggers[choice];
        if(!Paused && (key==Caps || trigger) && !OtherModifier()){
            bool ctrl=held(Ctrl);
            if(key==Caps && ctrl){history=true;post(History);return true;}
            if(trigger && ctrl==(choice>=3)){
                captured=key;needsCtrl=ctrl;
                unchecked{Stroke++;} Down=true;timer(true);
                return true;
            }
        }
        forwarded[key]=true;
        return false;
    }
    // true consumes only a claimed key or the cancellation Esc, never Ctrl.
    public bool Key(int key,bool up){
        if(key==Caps || key==F8 || key==F9 || key==Space)return Candidate(key,up);
        // The hook runs before Windows updates the released key's async state.
        // End on the last Ctrl up, but own the trigger's repeats until its up.
        if(up && needsCtrl && (key==Ctrl || (key==LeftCtrl && !held(RightCtrl)) ||
                               (key==RightCtrl && !held(LeftCtrl))))Finish();
        if(key==Esc && (escape || ((Active||Down) && !up))){
            if(!escape && !up){Down=false;timer(false);post(Cancel);}
            escape=!up;return true;
        }
        if(Active && !up && (key==9 || key==13 || key==18 || key==91 || key==92 || key==164 || key==165))ChangedTarget=true;
        return false;
    }
}
}
