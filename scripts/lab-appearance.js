// Temporary lab probe: sets the Mac's appearance as System Settings does, through SkyLight, and says what a new app sees.
ObjC.import('Foundation');
ObjC.import('AppKit');

function run(argv) {
  const bundle = $.NSBundle.bundleWithPath('/System/Library/PrivateFrameworks/SkyLight.framework');
  bundle.load;
  if (argv[0] === 'dark' || argv[0] === 'light') {
    ObjC.bindFunction('SLSSetAppearanceThemeLegacy', ['void', ['bool']]);
    $.SLSSetAppearanceThemeLegacy(argv[0] === 'dark');
  }
  ObjC.bindFunction('SLSGetAppearanceThemeLegacy', ['bool', []]);
  const style = $.NSUserDefaults.standardUserDefaults.stringForKey('AppleInterfaceStyle');
  const app = $.NSApplication.sharedApplication;
  const effective = ObjC.unwrap(app.effectiveAppearance.name);
  return `skylight dark: ${$.SLSGetAppearanceThemeLegacy()}, AppleInterfaceStyle: ${ObjC.unwrap(style)}, effective: ${effective}`;
}
