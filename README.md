<p align="center"><img src="app/logo.png" width="96" alt="Czft"></p>

<h1 align="center">Czft</h1>
<p align="center">By Lqpv</p>

[العربية](#العربية) | [English](#english)

<div dir="rtl">

## العربية

برنامج يحوّل **موتر من بلندر** (glb أو gltf أو fbx أو obj أو blend) إلى ملف سيارة في اللعبة (`zft`)، ويحطه مكان
سيارة من سيارات اللعبة في **VODKA** (GTA VI، نسخة إكس بوكس **1.0.2.1**). تسحب الموتر على النافذة، وتختار السيارة،
وتضغط «حوّل».

### المطلوب

- ويندوز 10 أو 11.
- **بلندر 4.2 أو أحدث** (مجاني من blender.org). البرنامج يشغّله بالخلفية، ويستخدم بايثون اللي معه، فما تحتاج تنزّل بايثون.
- **ملفات اللعبة**: المجلد اللي فيه `levels.rpf` و `game_scarlett_master.exe`. البرنامج يقرا منها سيارة اللعبة اللي بتستبدلها، وما ينشر منها شي.
- **VODKA**: مجلد `bin` اللي فيه `vodka.exe` ومجلد `mods`.
- مودل سيارة يحق لك تستخدمه.

### التثبيت

1. نزّل `Czft-v….zip` من صفحة الإصدارات (Releases) وفكّه في أي مكان.
2. شغّل **`Czft.exe`**. يدوّر بنفسه على بلندر وملفات اللعبة ومجلد VODKA. واللي ما يلقاه تحدده من الإعدادات (الترس فوق)، ومجلد VODKA من السطر اللي تحت.

إذا ويندوز طلع لك "Windows protected your PC" اضغط **More info** وبعدها **Run anyway** (البرنامج مو موقّع).

### الاستخدام

1. **اسحب ملف الموتر** على النافذة، أو اضغط على المربع وتختاره، أو أفلته على أيقونة `Czft.exe`. يقيس الموتر: المسافة بين العجلات والعرض وكم باب.
2. **اختار السيارة**: قائمة سيارات اللعبة مرتبة من الأقرب مقاس. يختار الأولى ويعطيك صورتين: موترك فوق سيارة اللعبة (الزرقاء)، والعجلات لازم تجي في الفتحات. إذا طلع مقلوب شغّل «اقلب الأمام والخلف».
3. **اضغط «حوّل»** (حوالي دقيقة أو دقيقتين). يطلع ملف `<السيارة>_hi.zft`. وإذا «ركّبها في اللعبة» شغّال يحطه في `mods\carloader` ويحط معه `carloader.dll`. شغّل اللعبة وطلّع السيارة (من منيو مثلاً).

**وش يسوي من نفسه:**
- يلقى عجلات الموتر ويشيلها، لأن اللعبة تركّب عجلات السيارة نفسها.
- يعرف وحدة القياس ويعدّل الحجم، ويدير الموتر إذا كان على المحور الثاني.
- يوزع القطع على أجزاء سيارة اللعبة: الصبغ (ويتغير لونه من الكراج)، والبلاستيك، والزجاج، والأنوار، والكراسي، والداخلية. ويخلي الأبواب والكبوت والشنطة تتحرك.
- يخفف الموتر لين يدخل في حدود اللعبة.

**إذا ما ضبط:**
- **ما لقى العجلات**: سمّ قطع الكفرات في بلندر بأسماء فيها `tire` أو `wheel`.
- **الصبغ طلع بلاستيك أو العكس**: سمّ خامة الصبغ بشي فيه `paint` أو `body`.
- إذا صار خطأ، التفاصيل في `data\last-run.log`.

### carloader.dll

مود صغير ينحط في مجلد `mods` حق VODKA. أي ملف في `mods\carloader` تقراه اللعبة بدل ملفها اللي بنفس الاسم
(`meritlx_hi.zft` بدل موديل `meritlx_hi`). سجله في `logs\carloader.log`. عشان ترجّع السيارة الأصلية احذف ملفها
من `mods\carloader`، وعشان تشيل المود كله احذف `carloader.dll` والمجلد.

### التحديثات

كل ما تفتح البرنامج يشوف إذا فيه نسخة جديدة في GitHub. إذا فيه، الزر اللي فوق يصير برتقالي («حدّث إلى v…»): تضغطه
فينزّل النسخة الجديدة، ويتأكد إنها نفس اللي في GitHub (SHA-256)، ويركّبها ويفتح البرنامج من جديد. إعداداتك وملفاتك
في مجلد `data` تبقى مثل ما هي.

### الحدود

- يستبدل **شكل** السيارة بس: القيادة والصوت والعجلات تبقى حقت سيارة اللعبة.
- قائمة السيارات فيها 129 سيارة (سيدان، كوبيه، دفع رباعي، بيك أب، فانات وغيرها)، والدراجات مو منها.
- نسخة اللعبة 1.0.2.1 بس. مجرّب مع VODKA.
- كل ملفات البرنامج وملفات الشغل في مجلد `data` جنب البرنامج.

### شكر

ملاحظات صيغة ملفات اللعبة من مشروع vicerpf (رخصة MIT، Ethan Aldrich).

### الرخصة

حقوق النشر (c) 2026 Lqpv. مسموح تنزّل الإصدارات الرسمية وتستخدمها لنفسك مجاناً. وممنوع تعيد نشرها أو تبيعها
أو تنشر نسخة معدّلة بدون إذن. التفاصيل في [LICENSE](LICENSE). GTA VI وأسماؤها لأصحابها، والبرنامج مو تابع لهم.

</div>

## English

Czft turns a **car model from Blender** (glb, gltf, fbx, obj or blend) into a game car file (`zft`) and puts it in the
place of one of the game's cars in **VODKA** (GTA VI, Xbox build **1.0.2.1**). Drop the model on the window, pick the
car, press convert.

### Requirements

- Windows 10 or 11.
- **Blender 4.2 or newer** (free, blender.org). Czft runs it in the background and uses the Python that comes with
  it, so there is no Python to install.
- **The game files**: the folder with `levels.rpf` and `game_scarlett_master.exe`. Czft reads the car it replaces from
  them; nothing of the game is shipped.
- **VODKA**: the `bin` folder with `vodka.exe` and its `mods` folder.
- A car model you have the right to use.

### Install

1. Download `Czft-v….zip` from the Releases page and unzip it anywhere.
2. Run **`Czft.exe`**. It finds Blender, the game files and VODKA by itself. Set what it cannot find in the settings
   (the gear at the top), and the VODKA folder from the bottom line.

If Windows shows "Windows protected your PC", click **More info**, then **Run anyway** (the app is not signed).

### Use

1. **Drop the model file** on the window, or click the box and pick it, or drop it on `Czft.exe`. Czft measures it:
   wheelbase, track, doors.
2. **Pick the car**: the game's cars, closest in size first. The first one is picked and two pictures show your model
   over the game car (blue): the wheels should sit in the wheel arches. If it comes out back to front, turn on the
   flip switch.
3. **Press convert** (a minute or two). Out comes `<car>_hi.zft`. With "put it in the game" on, it goes into
   `mods\carloader`, along with `carloader.dll`. Start the game and spawn that car (with Menyoo, for example).

What it does by itself: finds the model's wheels and leaves them out (the game puts its own on); works out the units
and turns the model when it lies along the other axis; sorts the pieces into the game car's parts (paint, which the
garage can recolour; trim; glass; lights; seats; interior), with doors, bonnet and boot that open; and reduces the
model until it fits the game's limits.

If it does not come out right: name the tyre pieces with `tire` or `wheel` in Blender; give the paint material a name
with `paint` or `body`. On an error, the details are in `data\last-run.log`.

### carloader.dll

A small mod for VODKA's `mods` folder. Any file in `mods\carloader` is read by the game in place of its own file of the
same name (`meritlx_hi.zft` for the model `meritlx_hi`). Log: `logs\carloader.log`. Delete a file from
`mods\carloader` to get the game's car back; delete `carloader.dll` and the folder to remove the mod.

### Updates

Every time it starts, Czft looks for a newer release on GitHub. When there is one, the button at the top turns orange
("update to v…"): click it to download the release, check it against the SHA-256 GitHub gives for it, put it in and
start again. Your settings and files in `data` are kept.

### Limits

- Only the **look** of the car changes: handling, sound and wheels stay the game car's.
- 129 cars to choose from (sedans, coupes, SUVs, pickups, vans and more); no bikes.
- Game build 1.0.2.1 only. Tested with VODKA.
- Everything Czft writes stays in the `data` folder beside it.

### Thanks

Game file format notes from vicerpf (MIT, Ethan Aldrich).

### Building

`app\build.cmd` builds `Czft.exe` with the C# compiler that comes with Windows. `loader\` is the Rust source of
`carloader.dll` (`cargo build --release`). `tools\release.ps1` builds both and makes the release zip.
`tools\measure.py <game files folder>` remakes `engine\cars.json`.

### License

Copyright (c) 2026 Lqpv. You may download the official releases and use them for yourself, free of charge. You may not
redistribute, sell, or publish modified versions without permission. See [LICENSE](LICENSE). GTA VI and its names
belong to their owners; Czft is not affiliated with or endorsed by them.
