<p align="center"><img src="app/logo.png" width="96" alt="Czft"></p>

<h1 align="center">Czft</h1>
<p align="center">By Lqpv</p>

[العربية](#العربية) | [English](#english)

<div dir="rtl">

## العربية

برنامج يحوّل **ملف موتر** (glb أو gltf أو obj، أو سيارة بصيغ GTA V: ‏yft أو dlc.rpf) إلى ملف سيارة في اللعبة
(`zft`)، ويحطه مكان سيارة من سيارات اللعبة، على **أي لانشر** من عائلة larp (مهما كان اسمه) (GTA VI، نسخة إكس بوكس **1.0.2.1**). تسحب الملف على
النافذة، وتختار السيارة، وتضغط «حوّل». **ما يحتاج بلندر ولا بايثون ولا أي برنامج ثاني.**

### المطلوب

- ويندوز 10 أو 11.
- **ملفات اللعبة**: المجلد اللي فيه `levels.rpf` و `game_scarlett_master.exe`. البرنامج يقرا منها سيارة اللعبة اللي بتستبدلها، وما ينشر منها شي.
- **لانشر اللعبة**: أي لانشر يحمّل المودات من مجلد `mods` (larp وكل اللي مبني عليه). البرنامج يتعرف عليه بدون ما يعتمد على اسمه.
- ملف سيارة يحق لك تستخدمه.

### الصيغ

- **glb / gltf / obj**: اللي يطلع من بلندر أو أي برنامج ثلاثي الأبعاد (File > Export). ملفات `blend` و `fbx` صدّرها glb أول.
- **سيارات GTA V**: ملف `yft` (والأحسن `اسم_hi.yft`)، وإذا ملف `ytd` جنبه يستفيد منه عشان يفرق الصبغ عن البلاستيك. أو ملف `dlc.rpf`
  حق مود Add-On كامل، إذا كان مفتوح (مو مشفّر). عجلات GTA V تنشال من نفسها، والأبواب والكبوت والشنطة تبقى تتحرك.

### التثبيت

1. نزّل `Czft-v….zip` من صفحة الإصدارات (Releases) وفكّه في أي مكان.
2. شغّل **`Czft.exe`**. يدوّر بنفسه على ملفات اللعبة ومجلد اللانشر. واللي ما يلقاه تحدده من الإعدادات (الترس فوق)، ومجلد اللانشر من السطر اللي تحت.

إذا ويندوز طلع لك "Windows protected your PC" اضغط **More info** وبعدها **Run anyway** (البرنامج مو موقّع).

### الاستخدام

1. **اسحب ملف الموتر** على النافذة، أو اضغط على المربع وتختاره، أو أفلته على أيقونة `Czft.exe`. يقيس الموتر: المسافة بين العجلات والعرض وكم باب.
2. **اختار السيارة**: قائمة سيارات اللعبة، الأنسب فوق، وعلى كل وحدة علامة: أخضر تناسب، أصفر عليها ملاحظة، أحمر ما تناسب. تقدر تكتب اسمها للبحث. يختار الأولى ويعطيك معاينة ثلاثية الأبعاد تدورها بالماوس: الموتر مثل ما بيطلع، بعجلات اللعبة في مكانها ومقاسها، والسواق على كرسي السيارة. إذا طلع مقلوب اضغط «اقلب الأمام والخلف».
   - **الفحص** تحت الصورة يقول لك قبل التحويل: هل المقاس قريب من سيارة اللعبة (صدامها هو اللي يبقى، ويرسم حدوده بخط منقط إذا ما طابق)، هل عجلاتها تدخل في فتحات الموتر، هل السواق يجي في مكانه، وش القطع اللي تبقى مسكّرة (تطلع حمرا في الصورة)، وهل تروح تفاصيل.
3. **اضغط «حوّل»** (ثواني). تطلع ملفات السيارة (`<السيارة>_hi.zft` وأخواته). وإذا «ركّبها في اللعبة» شغّال يحطها في `mods\carloader` ويحط معها `carloader.dll`. شغّل اللعبة وطلّع السيارة (من منيو مثلاً).

**وش يسوي من نفسه:**
- يلقى عجلات الموتر ويشيلها، لأن اللعبة تركّب عجلات السيارة نفسها.
- يعرف وحدة القياس، ويدير الموتر إذا كان على المحور الثاني.
- يخلي الموتر على **مقاسه الحقيقي**، وينقل عجلات سيارة اللعبة لمكان عجلات موترك (المسافة بين المحورين وعرضها)، فتجي في الفتحات حتى لو سيارة اللعبة أطول أو أقصر.
- يوزع القطع على أجزاء سيارة اللعبة: الصبغ (ويتغير لونه من الكراج)، والبلاستيك، والزجاج، والأنوار، والكراسي، والداخلية. ويخلي الأبواب والكبوت والشنطة تتحرك.
- يخفف الموتر لين يدخل في حدود اللعبة، ويسوي منه نسخة أخف للمسافات البعيدة.

**إذا ما ضبط:**
- **ما لقى العجلات**: سمّ قطع الكفرات بأسماء فيها `tire` أو `wheel` قبل التصدير.
- **الصبغ طلع بلاستيك أو العكس**: سمّ خامة الصبغ بشي فيه `paint` أو `body`.
- إذا صار خطأ، التفاصيل في `data\last-run.log`.

### carloader.dll

مود صغير ينحط في مجلد `mods` حق اللانشر (أي لانشر). أي ملف في `mods\carloader` تقراه اللعبة بدل ملفها اللي بنفس الاسم
(`meritlx_hi.zft` بدل موديل `meritlx_hi`). سجله في `logs\carloader.log`. عشان ترجّع السيارة الأصلية احذف ملفها
من `mods\carloader`، وعشان تشيل المود كله احذف `carloader.dll` والمجلد.

### التحديثات

كل ما تفتح البرنامج يشوف إذا فيه نسخة جديدة في GitHub. إذا فيه، الزر اللي فوق يصير برتقالي («حدّث إلى v…»): تضغطه
فينزّل النسخة الجديدة، ويتأكد إنها نفس اللي في GitHub (SHA-256)، ويركّبها ويفتح البرنامج من جديد. إعداداتك وملفاتك
في مجلد `data` تبقى مثل ما هي.

### الحدود

- يستبدل **شكل** السيارة بس: القيادة والصوت والعجلات تبقى حقت سيارة اللعبة، وجسم التصادم يبقى حقها (فاختر سيارة قريبة من حجم موترك).
- الألوان من سيارة اللعبة: الصبغ يتلون من الكراج، وصور (textures) الموتر الأصلية ما تنتقل.
- قائمة السيارات فيها 129 سيارة (سيدان، كوبيه، دفع رباعي، بيك أب، فانات وغيرها)، والدراجات مو منها.
- نسخة اللعبة 1.0.2.1 بس. مجرّب في اللعبة مع VODKA، واللانشرات الثانية من نفس العائلة تحمّله بنفس الطريقة.
- كل ملفات البرنامج وملفات الشغل في مجلد `data` جنب البرنامج.

### شكر

ملاحظات صيغة ملفات اللعبة من مشروع vicerpf (رخصة MIT، Ethan Aldrich).

### الرخصة

حقوق النشر (c) 2026 Lqpv. مسموح تنزّل الإصدارات الرسمية وتستخدمها لنفسك مجاناً. وممنوع تعيد نشرها أو تبيعها
أو تنشر نسخة معدّلة بدون إذن. التفاصيل في [LICENSE](LICENSE). GTA VI وأسماؤها لأصحابها، والبرنامج مو تابع لهم.

</div>

## English

Czft turns a **car model file** (glb, gltf or obj, or a car in GTA V formats: yft or dlc.rpf) into a game car file
(`zft`) and puts it in the place of one of the game's cars, on **any runner** of larp's family, whatever it is called (GTA VI, Xbox build **1.0.2.1**). Drop the
file on the window, pick the car, press convert. **No Blender, no Python, nothing else to install.**

### Requirements

- Windows 10 or 11.
- **The game files**: the folder with `levels.rpf` and `game_scarlett_master.exe`. Czft reads the car it replaces from
  them; nothing of the game is shipped.
- **The game's runner**: any runner that loads mods from a `mods` folder (larp and all its forks). The program tells it without going by its name.
- A car model you have the right to use.

### Formats

- **glb / gltf / obj**: what Blender or any 3D program exports (File > Export). Export `blend` and `fbx` files to glb
  first.
- **GTA V cars**: a `yft` file (best the `name_hi.yft`), with its `ytd` beside it when there is one (it helps tell paint from trim);
  or the `dlc.rpf` of a whole add-on mod, when it is an open (not encrypted) archive. GTA V wheels are left out by
  themselves, and doors, bonnet and boot keep opening.

### Install

1. Download `Czft-v….zip` from the Releases page and unzip it anywhere.
2. Run **`Czft.exe`**. It finds the game files and the runner's folder by itself. Set what it cannot find in the
   settings (the gear at the top), and the runner's folder from the bottom line.

If Windows shows "Windows protected your PC", click **More info**, then **Run anyway** (the app is not signed).

### Use

1. **Drop the model file** on the window, or click the box and pick it, or drop it on `Czft.exe`. Czft measures it:
   wheelbase, track, doors.
2. **Pick the car**: the game's cars, best fit first, each with a mark: green fits, amber has a remark, red does not
   fit. Type a name to search. The first one is picked and a 3D preview you turn with the mouse shows the model as it
   will be, with the game's wheels at their place and size and a driver on the game car's seat. If it comes out back
   to front, press the flip button.
   - **The check** under the picture tells you before converting: whether the size is near the game car's (its
     collision is what stays; a dashed box shows it when it does not match), whether its wheels fit the model's
     arches, whether the driver ends up in the seat, which panels stay shut (red in the picture), and whether detail
     is lost.
3. **Press convert** (seconds). Out come the car's files (`<car>_hi.zft` and its siblings). With "put it in the game"
   on, they go into `mods\carloader`, along with `carloader.dll`. Start the game and spawn that car (with Menyoo, for example).

What it does by itself: finds the model's wheels and leaves them out (the game puts its own on); works out the units
and turns the model when it lies along the other axis; keeps the model at its **real size** and moves the game car's
wheels to where the model has its own (wheelbase and track), so they sit in the arches even when the game car is
longer or shorter; sorts the pieces into the game car's parts (paint, which the
garage can recolour; trim; glass; lights; seats; interior), with doors, bonnet and boot that open; reduces the
model until it fits the game's limits, and makes a lighter copy of it for far distances.

If it does not come out right: name the tyre pieces with `tire` or `wheel` before exporting; give the paint material a name
with `paint` or `body`. On an error, the details are in `data\last-run.log`.

### carloader.dll

A small mod for the runner's `mods` folder (any runner). Any file in `mods\carloader` is read by the game in place of its own file of the
same name (`meritlx_hi.zft` for the model `meritlx_hi`). Log: `logs\carloader.log`. Delete a file from
`mods\carloader` to get the game's car back; delete `carloader.dll` and the folder to remove the mod.

### Updates

Every time it starts, Czft looks for a newer release on GitHub. When there is one, the button at the top turns orange
("update to v…"): click it to download the release, check it against the SHA-256 GitHub gives for it, put it in and
start again. Your settings and files in `data` are kept.

### Limits

- Only the **look** of the car changes: handling, sound and wheels stay the game car's, and so does its collision
  body (so pick a car near your model's size).
- Colours come from the game car: the paint takes the garage's colours; the model's own textures are not carried over.
- 129 cars to choose from (sedans, coupes, SUVs, pickups, vans and more); no bikes.
- Game build 1.0.2.1 only. Tested in the game with VODKA; the other runners of the family load it the same way.
- Everything Czft writes stays in the `data` folder beside it.

### Thanks

Game file format notes from vicerpf (MIT, Ethan Aldrich).

### Building

`app\build.cmd` builds `Czft.exe` (the window and the whole converter) with the C# compiler that comes with Windows. `loader\` is the Rust source of
`carloader.dll` (`cargo build --release`). `tools\release.ps1` builds both and makes the release zip.
`tools\measure.py <game files folder>` remakes `engine\cars.json`.

### License

Copyright (c) 2026 Lqpv. You may download the official releases and use them for yourself, free of charge. You may not
redistribute, sell, or publish modified versions without permission. See [LICENSE](LICENSE). GTA VI and its names
belong to their owners; Czft is not affiliated with or endorsed by them.
