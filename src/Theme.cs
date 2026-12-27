// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;

namespace Rech {
internal static class Theme {
    public static bool Light;
}

// Read the current palette at paint time, including in an already open window.
internal static partial class PaintKit {
    public static Color Ink          {get{return Theme.Light?Color.FromArgb(250,251,253):Color.FromArgb(29,30,33);}}
    public static Color Tile         {get{return Theme.Light?Color.FromArgb(237,240,245):Color.FromArgb(41,43,47);}}
    public static Color Edge         {get{return Theme.Light?Color.FromArgb(220,225,233):Color.FromArgb(52,54,59);}}
    public static Color Border       {get{return Theme.Light?Color.FromArgb(191,198,209):Color.FromArgb(63,65,70);}}
    public static Color Selected     {get{return Theme.Light?Color.FromArgb(220,229,242):Color.FromArgb(55,58,65);}}
    public static Color Accent       {get{return Theme.Light?Color.FromArgb(43,65,95):Color.FromArgb(212,216,223);}}
    public static Color PrimaryHover {get{return Theme.Light?Color.FromArgb(30,48,74):Color.FromArgb(238,240,244);}}
    public static Color White        {get{return Theme.Light?Color.FromArgb(29,34,43):Color.FromArgb(230,232,237);}}
    public static Color Quiet        {get{return Theme.Light?Color.FromArgb(84,96,113):Color.FromArgb(159,164,174);}}
    public static Color Disabled     {get{return Theme.Light?Color.FromArgb(136,144,157):Color.FromArgb(95,95,101);}}
    public static Color Orange       {get{return Theme.Light?Color.FromArgb(145,65,21):Color.FromArgb(227,177,142);}}
    public static Color Overlay      {get{return Theme.Light?Color.White:Color.FromArgb(24,25,28);}}
    public static Color OverlayText  {get{return Theme.Light?White:Color.White;}}
    public static Color OverlayHint  {get{return Theme.Light?Quiet:Color.LightGray;}}
}
}
