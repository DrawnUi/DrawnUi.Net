using AppKit;
using EmptyCode;

NSApplication.Init();
NSApplication.SharedApplication.ActivationPolicy = NSApplicationActivationPolicy.Regular;
NSApplication.SharedApplication.Delegate = new AppDelegate();
NSApplication.Main(args);
