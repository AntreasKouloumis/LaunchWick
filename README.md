<p align="center"><img src="assets/icon.png" width="96" alt="LaunchWick"></p>

# LaunchWick

A small panel that stays on top of your windows and ships every project in one folder. Open a project in Unity, Unreal, Android Studio or your code editor, commit, discard, publish a site or deploy a worker, each in one click.

**Every project, one spark from launch.** Part of [OpusGrade](https://github.com/AntreasKouloumis/OpusGrade).

## Download

**[Download LaunchWick.exe](https://github.com/AntreasKouloumis/LaunchWick/releases/latest/download/LaunchWick.exe)** for Windows 10 and 11.

Run it and click **Install**. It installs for you only, with no admin rights, adds a Start Menu entry and shows up in **Settings > Apps** with an uninstaller. Running a newer exe later updates it.

The exe is not code signed yet, so Windows may show "Windows protected your PC". Click **More info**, then **Run anyway**.

## How it works

Point LaunchWick at the folder that holds your projects. Every folder inside it becomes a row, sorted into a kind, and each kind gets its own buttons. LaunchWick guesses the kind from what is in the folder; change it in **Settings**.

| Kind | What LaunchWick looks for | Buttons |
|---|---|---|
| Suites | a folder with two or more git repos | Open, Run, Build, Commit and Discard for each repo, or all of them at once |
| Websites | a git repo with a Cloudflare `wrangler` config | Open, Open link, Run, Commit, Discard, Publish, Access, Unveil |
| Games | a Unity or Unreal project | Open in its engine, Build for Unity games, Commit, Discard |
| Apps | an Android, .NET, iOS, Flutter or React Native project | Open, Run, Build, Commit, Discard |
| Web apps | a Cloudflare worker that is not a git repo | Open, Open link, Run, Deploy |
| Other | any other git repo | Commit, Discard, and Run when it has a dev script |

A button only shows when the folder supports it. Run needs a built exe or an `index.html` for an app, a `dev` script in `package.json` for a site, or a `wrangler` config for a web app; Publish needs `develop` and `main` branches. Commit, Discard and Publish need a repo with an `origin`, such as one on GitHub.

## Buttons

| Button | What it does |
|---|---|
| Open link | Opens the live site in your browser. The address comes from Astro's `site` setting, a `homepage` in `package.json`, or the worker's route or custom domain. |
| Open | Opens each project in the program it is made for, found from its files. Unity: the editor version it asks for, or Unity Hub if that version is missing. Unreal: the engine Windows picks. Android, Flutter and React Native: Android Studio. .NET: Rider, else Visual Studio, else VS Code. Sites and web apps: VS Code, else WebStorm, Rider or Visual Studio. A project with several apps, or with an Android and a Windows part, shows a list to choose from. iOS projects need Xcode on a Mac, so they get Commit and Discard only. |
| Commit | Asks for a message, then commits everything and pushes, in a console you can watch. Leave the message empty to push only. |
| Discard | Lists every uncommitted change, then puts the repo back to its last commit. New files are only deleted when you tick the box. |
| Run | Apps, on their own or in a suite: starts the exe that a build put in the app's folder, or opens its `index.html` while there is none. Sites: `npm install`, then `npm run dev`. A web app without a `dev` script runs with `wrangler dev` on this PC only, without its access code. |
| Build | Android: runs the unit tests and the release build with Android Studio's Java and SDK, then puts the APK in the app's folder. .NET: publishes one exe with the .NET SDK, puts it in the app's folder and starts it. A running app is closed first if it knows `--quit`. LaunchWick looks for the project in the app's folder, in `android` and in `windows`, and in each repo of a suite. Unity: see [Unity games](#unity-games). |
| Publish | Merges `develop` into `main` and pushes. `main` keeps its own `src/data/flags.ts`, so a locked site stays locked. |
| Access | Sets who can see a site: visitors need a code, everyone gets in, or no one does. Saved as the worker's `UNLOCK_CODE` secret with wrangler, live at once. |
| Unveil | Merges `develop` into `main` and sets `unveiled = true` in `src/data/flags.ts`, after you confirm. |
| Deploy | `wrangler deploy`. |

The dot before each name turns amber when a repo has uncommitted files or unpushed commits. Hover it for the counts. A repo without an `origin` does not count.

Windows also shows a notification when a project gets changes to push: once per project, and again only after it was clean in between. Turn it off in **Settings > General**.

## Your own buttons

Put a bat in a `Controls` folder inside a project and it becomes a button. Its name decides the icon: `Run`, `Build`, `Commit`, `Publish`, `Deploy`, `Take Offline` or any other name. Where a bat does the same job as a built-in button, the built-in one shows. A `Build` bat for anything else, like `Build Docs.bat`, stays in the Build menu. LaunchWick picks up new bats and newly built Android apps while it runs.

To keep `Controls` out of a repo without touching its `.gitignore`, add `Controls/` to `.git/info/exclude`.

### Unity games

Every Unity game gets **Build**, which makes an APK. It needs no script: LaunchWick builds the scenes that are ticked in the scene list, with the player settings of the project, and names the APK after the folder and the version. For that it puts `Assets/LaunchWickBuild` in the project while Unity runs, and removes it afterwards. A project without any scene has no Build button.

A game can also bring its own build method, and then LaunchWick uses that one. It looks for a script in an `Editor` folder that calls `BuildPipeline.BuildPlayer` for `BuildTarget.Android`, with a static method without parameters named `Apk`, `BuildApk`, `Android`, `BuildAndroid` or `BuildFromControls`. The method should throw or exit with 1 when the build fails.

Unity runs without a window, in the version the project asks for, and then shows the newest APK in `Builds`. The project has to be closed in Unity. A failed build shows the reason, and the full log is `Logs/build.log` in the project.

### Several builds

With two or more builds, the Build menu also has **All builds**, which runs them one after another. A failed one does not stop the rest.

## The website setup

Publish, Access and Unveil follow one setup: work happens on `develop`, the live site deploys from `main`, the Cloudflare worker reads an `UNLOCK_CODE` secret to lock the site (`OPEN` lets everyone in, `CLOSED` keeps everyone out), and `src/data/flags.ts` holds `export const unveiled = false;` until launch.

## Install on Android

An Android app, a Unity game with an Android app id, or any other project with an `.apk` gets an **Install** button. Before the first build it says that there is nothing to install yet. It puts the newest APK on the phone or headset that is plugged in. LaunchWick looks in the project folder, in `Builds`, and where Android Studio, Flutter and React Native put theirs. It needs adb, which comes with Android Studio, and USB debugging turned on in the device's developer options.

**Install** in the phone app needs no cable and no adb: the newest APK travels through the relay and is installed on that phone.

## Phone app

[LaunchWick Mobile](https://github.com/AntreasKouloumis/LaunchWickMobile) is an Android app with the same projects and buttons. In **Settings > Phone app**, click **Pair a phone** and scan the code. The first time, LaunchWick puts a small relay on your own Cloudflare account: log in when the browser asks. The free plan is enough, and it needs [Node.js](https://nodejs.org). **Run** in the app starts a website or web app on this PC and opens it on the phone. Messages are encrypted between the phone and this PC. The relay is `assets/relay.js`; to run your own, change its address on the same page.

## Phone remote

LaunchWick can serve a phone page with your projects, their dots and their commit, publish and deploy buttons. It is off by default and answers only on `localhost:47231`.

1. In the [Cloudflare One dashboard](https://one.dash.cloudflare.com), set up a private web application for `http://localhost:47231` on a subdomain of yours, with an email policy that lets only you in.
2. Run the tunnel commands it shows for Windows, so the tunnel runs as a service on this PC.
3. In LaunchWick's Settings, turn on the phone remote and fill in your team domain, the application's AUD tag and the phone address. A QR code for the address appears below them.
4. Scan the code with your phone, sign in with the emailed code, and add the page to your home screen.

Every request must carry a valid Cloudflare Access token for your team and app, so the page refuses anything that skipped the sign-in. Open and Run stay on the PC.

## Settings

Right-click LaunchWick and pick **Settings**, or click the gear, for:

- **Theme:** Default, Darcula, Dark Modern, Dracula, Nord, Catppuccin Mocha, Solarized Light.
- **Position:** a corner of the screen, or Free: wherever you drag it. A drag leaves the padding alone, so a corner picked in the right-click menu brings back the old place.
- **Sections:** the order of the kinds on the panel.
- **Projects:** which folders show, and the kind of each.
- **Start with Windows.**

Right-click a project to move it or open its folder.

## Build from source

LaunchWick is one C# file. `build.bat` compiles it with the C# compiler that ships with Windows (.NET Framework 4.8), so there is nothing to install. It then starts the new exe, which installs or updates itself. With the .NET SDK, `dotnet publish -c Release -o bin/out` builds the same app from `LaunchWick.csproj`. LaunchWick's own Build button uses that.

## Uninstall

**Settings > Apps > LaunchWick > Uninstall.** Your projects and bats stay where they are.

## License

MIT. Made by [Antreas Kouloumis](https://www.antreaskouloumis.com).
