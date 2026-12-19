# Logo screen

`logo-screen.png` is the logo screen for LLMfit For Windows: a 1920 x 1080 picture with the app's icon and name, the
community notice, "Developed at UCL Computer Science, in collaboration with UCL IXN partnerships.", the publisher and
the copyright line. It is a picture to show with the screenshots, not a screen inside the app.

The words match `ProductInfo` (About), the colours are the app's light theme (`Themes/Tokens.xaml`) and the icon is
`assets/icon/AppIcon.svg`. There is no UCL logo.

## Making it again

Change `logo-screen.html` beside this file, then take a 1920 x 1080 picture of it with Edge or Chrome:

```powershell
& "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe" --headless=new --hide-scrollbars `
  --force-device-scale-factor=1 --allow-file-access-from-files --window-size=1920,1080 `
  --screenshot="$PWD\assets\logo-screen\logo-screen.png" "file:///$PWD/assets/logo-screen/logo-screen.html"
```
