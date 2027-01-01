# Changelog

## Unreleased

- Every foldable tab has the same right-click menu, in its own colours: open or fold, **Settings**, **Position**, **Start with Windows** and **Quit**. **Open projects folder** is still there.
- Dragging the panel switches its position to **Free** and leaves the padding alone. Picking a corner again brings the panel back to its old place.
- Folded or behind other windows, LaunchWick looks for changed files every 5 minutes. Before, it did so every 30 seconds. Commits and pushes still show at once, and so do all changes when you open it.
- On the phone page, a build, commit, install or site that is running can be minimized into a bubble and opened again. It keeps running, and the bubble turns into a check mark or an exclamation mark with its name when it ends. Before, closing the window lost it.
- What runs on the PC is still there after the page was closed and opened again.
- An install shows a thin bar with its percentage, in the window and on the bubble.

## 0.3.22

- A build of one app in a suite names the app and the suite, for example "Build HabitHell of VitaGrade", on the panel and the phone. Before, the phone said "Build VitaGrade" for each of them.
- Phone apps are named in one way: **Build** says "LaunchWick Mobile", with a space, and **Install** says "LaunchWick". Before, both said "LaunchWickMobile".

## 0.3.21

- **Open** picks the program by itself, for every project and each repo of a suite: Unity, Unreal, Android Studio, or a code editor (Rider, Visual Studio or VS Code). A project with one app opens at once; with several, Open lists them. Before, a suite had Open for games only.
- **Open app** is now part of **Open**.
- A game that no Unity has opened yet opens in a newer installed version when the one it asks for is missing, as Build does.

## 0.3.20

- **Build** shows for every Unity game. A game without a build method of its own gets one from LaunchWick, which is in the project only while Unity runs. Before, such a game had no Build button.
- A Unity game that is open in Unity says so at once.

## 0.3.19

- **Build** no longer needs a bat for Unity games. A game whose code has a build method for Android gets it, on the panel and the phone. A `Build APK` bat no longer shows there.
- A failed Unity build says why: the first compile error, the project is open in Unity, or Unity has no license.
- **Commit** and **Discard** show once a repo is linked to GitHub. Before, a repo without an `origin` had both, and the push failed. The dot and the counts skip such a repo too, and its buttons come by themselves once it is linked.
- **Install** shows for every Android app and Unity game with an Android app id, also before the first build. Without an APK it says to build first.
- Windows notifications when a project gets changes to push, once per project until it is clean again. Click one to open the panel. They can be turned off in **Settings > General**.

## 0.3.18

- The arrow in the corner of the windows on the phone page points down, because it closes them. Before, it pointed up.
- **Build** no longer needs a bat: Android and .NET apps get it from their project files, on the panel and the phone. A `Build` bat for the same app no longer shows.
- LaunchWick has a `LaunchWick.csproj`, so its own Build button needs no bat either.
- **Run** no longer needs a bat for apps, on their own or in a suite. It starts the exe a build left in the app's folder, or opens its page while there is no exe.
- Folded, the close button sits closer to the edge of the panel.

## 0.3.17

- **Install** works from the phone app, without a cable. The app travels through the encrypted relay and lands on the phone you tapped it on.

## 0.3.16

- **Install** appears as soon as an app is built. Before, it waited until a bat changed or LaunchWick restarted.
- A leftover debug build no longer shows as a second app in the Install menu.

## 0.3.15

- Projects with two or more `Build` bats get **All builds** in the Build menu, on the panel and the phone. It runs them one after another, and a failed one does not stop the rest.
- A failed build names the bat that failed.
- The phone app gets the names of the projects with changes, so it can notify you about them.

## 0.3.14

- The button next to a phone in **Settings > Phone app** says Unpair, like the one on the phone.

## 0.3.13

- The phone page has settings: the bubble, its number, notifications, the seven themes of the panel, and Unpair. In a browser it has the themes.

## 0.3.12

- The phone app's bubble gets the number of projects with an amber dot, and a new number as soon as it changes.

## 0.3.11

- Commits in a repo or branch that was never pushed now count as not pushed. Before, LaunchWick said there was nothing to commit.
- Apps that keep their Android project in an `android` folder, like HabitHell, get the Open app button.

## 0.3.10

- Dropdowns mark only the chosen item. Pointing at another item no longer moves the mark to it.

## 0.3.9

- Buttons for your own bats no longer repeat the project name: `Portfolio Admin.bat` in Portfolio says Open Portfolio Admin.

## 0.3.8

- Settings has a Phone app page: pair the LaunchWick Android app with one scan, with no domain or tunnel, and remove a phone at any time. The first pairing puts the relay on your own Cloudflare account.
- Projects with an APK get an Install button: it puts the newest one on the Android device that is plugged in, over USB debugging.
- Run on the phone app starts a website or web app on this PC, without a window, and opens it on the phone. It stops 10 minutes after the phone closes it. A site that already runs on this PC is opened as it is.
- Every project keeps its own port when it runs, so two sites can run at once.
- Paired phones get the result of every job a phone started, also after a lost connection.
- Web apps get a Run button: the worker runs on this PC with `wrangler dev`, without its access code, and opens in the browser.
- Take Offline is no longer a standard button for web apps. Add a `Take Offline.bat` to a project's `Controls` folder to keep it there.
- Suggested commit messages say what changed: the new changelog lines, else the functions, versions, sections or words in the diff. With many files the biggest work comes first, such as a redesign or a new app, and small edits come last.
- Folded, the tab is 200 px wide again, the same size and shape as a folded RibbonFeed.
- Build buttons run without a console window and show a message only when the build fails.
- Starting a downloaded or built copy that is already installed opens it instead of offering an update.
- Every window shows the app icon in its top left corner.

## 0.3.7

- Padding: drag the panel anywhere and it keeps that distance from the nearest corner, or type the X and Y in Settings.
- Settings, Commit, Discard, Access and every message look like Windows 11: pages, cards, switches, rounded fields and a title in line with the content.
- The mouse wheel over a dropdown in Settings scrolls the list instead of changing the choice.

## 0.3.6

- Folded, the panel shows only unfold and close, in a 200 px tab, the same width as a folded RibbonFeed.
- Bar button tooltips match RibbonFeed: Reload, Settings, Fold, Unfold, Close LaunchWick.

## 0.3.5

- The phone remote shows the new firework icon in its header, browser tab and home screen icon.

## 0.3.4

- New app icon: the LaunchWick firework, on the panel, the exe, the Start Menu and the phone remote.

## 0.3.3

- Discard on the phone remote, with the same sheet as the panel: every file it throws away, a box for new files, and a red Discard button.
- Helper bats like Commit Message.bat stay off the panel again.

## 0.3.2

- Every phone remote sheet has a fold button, the panel's ^, to close it.
- No hidden list of bat names: every bat in a project's Controls folder shows as a button.

## 0.3.1

- The phone remote loads much faster: it reuses the panel's change counts and builds the rows in parallel, and shows the last list at once while the PC answers.

## 0.3.0

- Phone remote: a phone page for your projects, reached through a Cloudflare Tunnel and signed in with Cloudflare Access. Off until you turn it on in Settings. Settings shows its status and a QR code for your phone.

## 0.2.0

- A simpler icon: one flame in one colour.
- Committing all repos of a suite gives each repo its own file list and its own suggested message.
- The commit message box wraps and grows, so a long message shows in full.

## 0.1.0

First public release.

- One always-on-top panel for every project in a folder, sorted into Suites, Websites, Games, Web apps and Other.
- Built-in buttons by kind: Open in Unity or Unreal, Run, Commit, Discard, Publish, Access, Unveil, Deploy and Take offline.
- Open link for websites and web apps, from Astro's site setting or the worker's route.
- Apps: Android, iOS, Flutter and React Native projects, opened in Android Studio, with Run for Flutter and React Native.
- Your own bats in a project's `Controls` folder become buttons too.
- Status dot per project for uncommitted files and unpushed commits.
- Seven themes, corner placement, section order, Start with Windows.
- Installs itself for the current user, with a Start Menu entry and an uninstaller in Settings > Apps.
