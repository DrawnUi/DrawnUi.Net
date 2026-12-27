// Mirrors the using block the DrawnUI Fiddle wraps around every snippet
// (see RoslynCompiler.Prefix). Keep these in sync: a fiddle snippet pasted into
// MainPage.CreateMainContent() must compile here without adding a single using.
//
// System, System.Linq and System.Collections.Generic come from ImplicitUsings.

global using AppoMobi.Gestures;
global using AppoMobi.Specials;
global using DrawnUi;
global using DrawnUi.Controls;
global using DrawnUi.Draw;
global using DrawnUi.Views;
global using DrawnUi.Droid;
global using SkiaSharp;

// Android's own names that DrawnUI has too
global using Color = DrawnUi.Color;
