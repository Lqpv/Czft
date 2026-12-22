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
- **سيارات GTA V**: ملف `yft` (والأحسن `اسم_hi.yft`) **ومعه ملف `ytd` جنبه** (و `اسم+hi.ytd` إذا موجود): منه ينقل **صور الموتر**
  (الداخلية والطبلون والتفاصيل والشعارات والكتابات). أو ملف `dlc.rpf` حق مود Add-On كامل، إذا كان مفتوح (مو مشفّر).
  عجلات GTA V تنشال من نفسها، والأبواب والكبوت والشنطة تبقى تتحرك.

### التثبيت

1. نزّل `Czft-v….zip` من صفحة الإصدارات (Releases) وفكّه في أي مكان.
2. شغّل **`Czft.exe`**. يدوّر بنفسه على ملفات اللعبة ومجلد اللانشر. واللي ما يلقاه تحدده من الإعدادات (الترس فوق)، ومجلد اللانشر من السطر اللي تحت.

إذا ويندوز طلع لك "Windows protected your PC" اضغط **More info** وبعدها **Run anyway** (البرنامج مو موقّع).

### الاستخدام

1. **اسحب ملف الموتر** على النافذة، أو اضغط على المربع وتختاره، أو أفلته على أيقونة `Czft.exe`. يقيس الموتر: المسافة بين العجلات والعرض وكم باب.
2. **اختار السيارة**: قائمة سيارات اللعبة، الأنسب فوق، وعلى كل وحدة علامة: أخضر تناسب، أصفر عليها ملاحظة، أحمر ما تناسب. تقدر تكتب اسمها للبحث. يختار الأولى ويعطيك معاينة ثلاثية الأبعاد تدورها بالماوس: الموتر مثل ما بيطلع، بعجلات اللعبة في مكانها ومقاسها، والسواق على كرسي السيارة. إذا طلع مقلوب اضغط «اقلب الأمام والخلف».
   - **الفحص** تحت الصورة يقول لك قبل التحويل: هل المقاس قريب من سيارة اللعبة (صدامها هو اللي يبقى، ويرسم حدوده بخط منقط إذا ما طابق)، هل عجلاتها تدخل في فتحات الموتر، هل السواق يجي في مكانه، وش القطع اللي تبقى مسكّرة (تطلع حمرا في الصورة)، وهل تروح تفاصيل.
3. **اضغط «حوّل»** (ثواني). تطلع ملفات السيارة (`<السيارة>_hi.zft` وأخواته، وملف صورها `<السيارة>.ctex` إذا الموتر من GTA V). وإذا «ركّبها في اللعبة» شغّال يحطها في `mods\carloader` ويحط معها `carloader.dll`. شغّل اللعبة وطلّع السيارة (من منيو مثلاً).

**وش يسوي من نفسه:**
- يلقى عجلات الموتر ويشيلها، لأن اللعبة تركّب عجلات السيارة نفسها.
- يعرف وحدة القياس، ويدير الموتر إذا كان على المحور الثاني.
- يخلي الموتر على **مقاسه الحقيقي**، وينقل عجلات سيارة اللعبة لمكان عجلات موترك (المسافة بين المحورين وعرضها)، فتجي في الفتحات حتى لو سيارة اللعبة أطول أو أقصر.
- يوزع القطع على أجزاء سيارة اللعبة: الصبغ (ويتغير لونه من الكراج)، والبلاستيك، والزجاج، والأنوار، والكراسي، والداخلية. ويخلي الأبواب والكبوت والشنطة تتحرك.
- **ينقل صور سيارات GTA V**: الداخلية والطبلون والعدادات والتفاصيل برّا، والشعارات والكتابات اللي على البدي، تطلع بصورها الأصلية وبدقة عالية.
- يربط **كل نقطة** في الموتر بمكانها هي في قفص الصدمة حق سيارة اللعبة، فلما تصدم ينعفس البدي عفسة طبيعية مثل سيارات اللعبة وما تتمطط منه قطع ولا تطلع أشواك.
- ينقل **مفاصل الأبواب والكبوت والشنطة** لمكانها في موترك، فالباب يفتح على حافته هو مو على مفصل سيارة اللعبة.
- يخفف الموتر لين يدخل في حدود اللعبة (ويوزع التفاصيل على أجزاء أكثر عشان يبقى منها أكثر)، ويسوي منه نسخة أخف للمسافات البعيدة.

**إذا ما ضبط:**
- **ما لقى العجلات**: سمّ قطع الكفرات بأسماء فيها `tire` أو `wheel` قبل التصدير.
- **الصبغ طلع بلاستيك أو العكس**: سمّ خامة الصبغ بشي فيه `paint` أو `body`.
- إذا صار خطأ، التفاصيل في `data\last-run.log`.

### التركيب داخل ملفات اللعبة (خيار إضافي)

الطريقة العادية تحط ملفات الموتر في `mods\carloader` وما تلمس ملفات اللعبة. وفيه طريقة ثانية للمتقدمين تشغّلها من الإعدادات (الترس) ← «متقدم»،
«داخل ملفات اللعبة نفسها»: تكتب ملفات الموتر **داخل `levels.rpf` نفسه** مكان ملفات السيارة الأصلية، مثل باكات السيارات
اللي تبدّل ملفات اللعبة.

- **قبل أي تغيير** يحفظ البرنامج اللي بيتغيّر من ملف اللعبة (فهرس الأرشيف وطول الملف) في مجلد `Czft-backup` جنب
  ملفات اللعبة. لا تحذف هالمجلد طول ما فيه سيارات داخل الملف.
- **الترجيع**: الإعدادات (الترس) ثم «رجّع ملف اللعبة الأصلي». يرجع الملف مثل ما كان بالضبط، بايت ببايت، والسيارات اللي
  داخله ترجع سيارات اللعبة.
- ملف اللعبة يكبر من 150 إلى 700 ميقا لكل فئة سيارات تركّب فيها، مرة وحدة للفئة (أرشيف الفئة ينتسخ لآخر الملف ومعه
  مكان فاضي للسيارات الجاية).
- **تنبيه:** هالطريقة تكتب في ملف اللعبة نفسه، وفيه احتمال يخرب الملف وما تشتغل اللعبة (لانشر ما يدعمها، انقطاع وقت الكتابة، تحديث للعبة). خل عندك نسخة من ملفات اللعبة ترجع لها. الطريقة العادية (`mods\carloader`) ما تلمس ملفات اللعبة.
- **البرنامج يتأكد من لانشرك أول:** ما يكتب في ملف اللعبة إلا بعد ما `carloader.dll` يشوف اللعبة شغّالة في لانشرك ويكتب `mods\carloader\archives-ok.txt`. أول مرة تفعّل الخيار يحط البرنامج اللودر الجديد ويطلب منك تشغّل اللعبة مرة وحدة. اللانشر اللي يشغّل اللعبة من نسخة معاد بناؤها ما يدعم هالطريقة، والخيار يبقى مقفول فيه.
- اللعبة لازم تكون مسكّرة وقت التركيب والترجيع.
- `carloader.dll` يبقى مطلوب في `mods`: اللعبة تتأكد من توقيع فهرس الأرشيف وترفض المعدّل، وهو اللي يوقف هالفحص طول ما
  الملف `mods\carloader\archives.txt` موجود. وصور الموتر (`ctex`) تجي منه مثل الطريقة العادية.
- شكل الموتر وتضرره **نفس الطريقة العادية بالضبط** (نفس الملفات): اللي يتغيّر مكانها بس.
- إذا تحدّثت اللعبة أو تغيّر `levels.rpf` من برنامج ثاني بعد التركيب، البرنامج ما يلمسه ويقول لك.

### سيارة جديدة جنب سيارات اللعبة

شغّل **«سيارة جديدة»** قبل ما تضغط «حوّل وركّب»، وموترك ينضاف للعبة كسيارة مستقلة باسمها: سيارة اللعبة اللي اخترتها تبقى مثل ما هي، وموترك ياخذ منها المكينة والعجلات والقيادة فقط. تنحط ملفاته في `mods\carloader\new`.

- **تطلّعها من داخل اللعبة:** اضغط `F4` وتطلع قائمة بسياراتك الجديدة بأسمائها، اختار وحدة وتطلع وأنت راكبها. الزر يتغيّر من إعدادات البرنامج (الترس)، ومنها بعد تطفي الركوب أو القائمة كلها. يتغيّر من التشغيل الجاي للعبة.
- **أنوارها منها:** لمبات سيارة اللعبة ما تطلع عليها، واللمبات الخلفية ونور اللوحة تشتغل في مكانها على موترك، وأشرطة الـ LED حقت سيارة اللعبة (إذا لها) تنتقل للمبات موترك الخلفية.
- **الكراج:** الملصقات (livery) تجي في مكانها على موترك، والكبوت ياخذ صبغ الكراج، وزجاج الأبواب زجاج اللعبة فينزل ويتضلل. هذا الجزء لسه يتحسن وما يضبط على كل موتر.
- **«عدّل»** في صفحة «سياراتي المركّبة» يفتح الموتر بنفس إعداداته عشان تغيّر وتركّب من جديد.

**البرنامج محرر بثلاث أعمدة:** الأقسام يمين (الموتر، سيارة اللعبة، المقاس والاتجاه، لوحة الأرقام، التصادم، قطع سيارة اللعبة، الفحص)، والمعاينة في النص، وإعدادات القسم يسار. المعاينة تعرض الموتر بصوره الحقيقية وتختار لون صبغه: الزر اليسار يلف، اليمين يحرّك، العجلة تقرّب، وضغطتين توسّط.

**قبل التركيب** تقدر: تشوف سيارة اللعبة لحالها ووش يبقى من قطعها، تحذف أي قطعة منها بضغطة، تسحب النقط الخضراء تعدّل التصادم، تغيّر حجم الموتر، وتنزّل أو ترفع المكينة.

**لوحة الأرقام:** في قسمها تنرسم اللوحة على موترك وتحطها وين ما تبي: اسحبها، أو اسحب أسهمها الثلاثة، أو بأزرار السنتي، أو بأسهم الكيبورد (مع Shift خمسة سنتي). وخيار «تلصق على جسم الموتر» يخليها تجلس على السطح لحالها.

**ملف الصور (ytd):** إذا الموتر من GTA V يسألك البرنامج عن ملف صوره، وتختاره من أي مجلد وبأي اسم. إذا كان جنب الموتر بنفس اسمه ياخذه من نفسه.

### السيارات المركّبة وحذفها

صفحة **«سياراتي المركّبة»** في أعلى البرنامج: قائمة بكل موتر ركّبه البرنامج في لانشرك. اضغط «احذف» جنب أي موتر، أو «احذف الكل»، وترجع سيارة اللعبة الأصلية مكانها. السيارات اللي داخل ملف اللعبة تنحذف كلها مع بعض (بترجيع الملف الأصلي). اللعبة لازم تكون مسكّرة.

### carloader.dll

مود صغير ينحط في مجلد `mods` حق اللانشر (أي لانشر). أي ملف في `mods\carloader` تقراه اللعبة بدل ملفها اللي بنفس الاسم
(`meritlx_hi.zft` بدل موديل `meritlx_hi`)، وملفات `ctex` فيها صور السيارات المحوّلة ويعطيها اللعبة. سجله في
`logs\carloader.log`. عشان ترجّع السيارة الأصلية احذف ملفاتها من `mods\carloader` (ملفات `zft` وملف `ctex`)، وعشان
تشيل المود كله احذف `carloader.dll` والمجلد.

السيارات المحوّلة بهالنسخة تحتاج `carloader.dll` اللي معها (النسخة القديمة منه ما تعطي اللعبة الصور).

### التحديثات

كل ما تفتح البرنامج يشوف إذا فيه نسخة جديدة في GitHub. إذا فيه، الزر اللي فوق يصير برتقالي («حدّث إلى v…»): تضغطه
فينزّل النسخة الجديدة، ويتأكد إنها نفس اللي في GitHub (SHA-256)، ويركّبها ويفتح البرنامج من جديد. إعداداتك وملفاتك
في مجلد `data` تبقى مثل ما هي.

### الحدود

- يستبدل **شكل** السيارة بس: القيادة والصوت والعجلات تبقى حقت سيارة اللعبة، وجسم التصادم يبقى حقها (فاختر سيارة قريبة من حجم موترك).
- صور الموتر تنتقل من **سيارات GTA V** بس (ملفات glb و gltf و obj تطلع بألوان سيارة اللعبة). الصبغ يبقى صبغ اللعبة عشان يتلون من الكراج، فتلبيسات (liveries) GTA V ما تنتقل. والزجاج والأنوار بخامات سيارة اللعبة.
- صور كل سيارة محوّلة تاخذ مكان صورة تلبيسة وحدة من تلبيسات اللعبة (فيه 24 مكان)، فالتلبيسة ذيك تطلع بصور موترك لو انلبست.
- قائمة السيارات فيها 129 سيارة (سيدان، كوبيه، دفع رباعي، بيك أب، فانات وغيرها)، والدراجات مو منها.
- نسخة اللعبة 1.0.2.1 بس. مجرّب في اللعبة مع VODKA، واللانشرات الثانية من نفس العائلة تحمّله بنفس الطريقة.
- كل ملفات البرنامج وملفات الشغل في مجلد `data` جنب البرنامج (ومجلد `Czft-backup` جنب ملفات اللعبة إذا ركّبت داخلها).

### شكر

ملاحظات صيغة ملفات اللعبة من مشروع vicerpf (رخصة MIT، Ethan Aldrich).

### الرخصة

حقوق النشر (c) 2026 Lqpv. مسموح تنزّل الإصدارات الرسمية وتستخدمها لنفسك مجاناً. وممنوع تعيد نشرها أو تبيعها
أو تنشر نسخة معدّلة بدون إذن. التفاصيل في [LICENSE](LICENSE). GTA VI وأسماؤها لأصحابها، والبرنامج مو تابع لهم.

</div>

خط البرنامج IBM Plex Sans Arabic، موجود داخل `Czft.exe` برخصة SIL Open Font License 1.1 (`app/fonts/OFL.txt`).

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
- **GTA V cars**: a `yft` file (best the `name_hi.yft`) **with its `ytd` beside it** (and `name+hi.ytd` when there is one): the
  **car's pictures** come from it (interior, dashboard, trim, badges and lettering); or the `dlc.rpf` of a whole add-on mod,
  when it is an open (not encrypted) archive. GTA V wheels are left out by themselves, and doors, bonnet and boot keep opening.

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
3. **Press convert** (seconds). Out come the car's files (`<car>_hi.zft` and its siblings, and its pictures in `<car>.ctex`
   when the model is a GTA V car). With "put it in the game" on, they go into `mods\carloader`, along with `carloader.dll`.
   Start the game and spawn that car (with Menyoo, for example).

What it does by itself: finds the model's wheels and leaves them out (the game puts its own on); works out the units
and turns the model when it lies along the other axis; keeps the model at its **real size** and moves the game car's
wheels to where the model has its own (wheelbase and track), so they sit in the arches even when the game car is
longer or shorter; sorts the pieces into the game car's parts (paint, which the
garage can recolour; trim; glass; lights; seats; interior), with doors, bonnet and boot that open; **carries a GTA V
car's pictures over** (interior, dashboard, gauges, outside trim, and the badges and lettering on the body, at their
own look and in high detail); gives **every vertex** its own place in the game car's crash cage, so a crash dents the
body the way the game's own cars dent, with no piece pulled out of shape and no spikes; moves the **hinges of the
doors, bonnet and boot** to where they are on your car, so a door opens about its own edge and not about the game
car's hinge; reduces the model until it fits the game's limits (spreading the detail
over more of the game car's parts, so more of it stays), and makes a lighter copy of it for far distances.

If it does not come out right: name the tyre pieces with `tire` or `wheel` before exporting; give the paint material a name
with `paint` or `body`. On an error, the details are in `data\last-run.log`.

### Installing inside the game's files (optional)

The usual way puts the car's files in `mods\carloader` and leaves the game's files alone. A second way for advanced users, turned on in the settings (the gear) under "Advanced",
"inside the game's own files", writes the car's files **inside `levels.rpf` itself**, in the place of the game car's
own files, the way car packs that rewrite the game's files do.

- **Before any change** Czft keeps what will change of the game's file (the archive's table and the file's length) in
  a `Czft-backup` folder beside the game files. Do not delete that folder while cars are inside the file.
- **Undo**: settings (the gear), then "put the game's own file back". The file is again exactly what it was, byte for
  byte, and the cars inside it are the game's own again.
- The game's file grows by 150 to 700 MB for each class of cars you install into, once per class (the class's archive
  is copied to the end of the file with room for more cars).
- **Warning:** this way writes in the game's own file, and it may leave the file damaged and the game not starting (a runner that does not support it, a write cut short, a game update). Keep a copy of your game files to go back to. The usual way (`mods\carloader`) never touches the game's files.
- **Czft checks your runner first:** it writes in the game's file only after `carloader.dll` has seen the game running in your runner and written `mods\carloader\archives-ok.txt`. The first time you turn the option on, Czft puts the new loader in place and asks you to start the game once. A runner that runs the game from a rebuilt copy of its code does not support this way, and the option stays off there.
- The game must be closed while installing and while undoing.
- `carloader.dll` is still needed in `mods`: the game checks a signature over the archive's table and refuses a changed
  one, and the mod turns that check off while the file `mods\carloader\archives.txt` is there. The car's pictures
  (`ctex`) come through it as usual.
- The car looks and crashes **exactly as with the usual way** (the same files): only where they are kept changes.
- If the game is updated, or `levels.rpf` is changed by another program after installing, Czft leaves it alone and
  says so.

### A new car beside the game's cars

Turn on **«سيارة جديدة»** (new car) before you press convert and install, and your model is added to the game as a car of its own, under its own name: the game car you picked stays as it is, and your model takes only its engine, wheels and handling. Its files go to `mods\carloader\new`.

- **Spawn it in the game:** press `F4` for a list of your new cars by name, and pick one: it comes with you in the driver's seat. The key is changed in the program's settings (the gear), where the seating or the whole list can also be turned off. It applies from the next start of the game.
- **Its own lamps:** the game car's lamps do not show on it, the rear lamps and the plate lamp work at their place on your model, and the game car's LED strips (when it has them) are moved onto your model's rear lamps.
- **The garage:** liveries sit where they should on your model, the bonnet takes the garage's paint, and the door glass is the game's own, so it rolls down and takes tint. This part is still being improved and does not come out right on every model.
- **«عدّل»** (edit) on the installed cars page opens the model again with the settings it was made with.

**The program is an editor in three columns:** the sections on the right (model, game car, size and direction, number plate, collision, game-car pieces, check), the preview in the middle, and the chosen section's settings on the left. The preview shows the model with its own pictures and a paint colour you pick: left button turns, right button moves, the wheel zooms, a double click centres.

**Before installing** you can: look at the game car alone and at what is left of it, delete any of its parts with a click, drag the green points to change the collision, change the model's size, and lower or raise the engine.

**The number plate:** its section draws the plate on your model and you put it where you like: drag it, drag one of its three arrows, use the centimetre buttons, or the arrow keys (five centimetres with Shift). "Stick to the body" keeps it on the surface by itself.

**The pictures file (ytd):** for a GTA V model the program asks for its pictures file, from any folder and under any name. One beside the model with the same name is taken by itself.

### Installed cars and removing them

The **"My installed cars"** page at the top of the window: a list of every car Czft put in your runner. Press "Remove" beside a car, or "Remove all", and the game's own car is back in its place. Cars inside the game's file go all together (by putting the game's own file back). The game must be closed.

### carloader.dll

A small mod for the runner's `mods` folder (any runner). Any file in `mods\carloader` is read by the game in place of its own file of the
same name (`meritlx_hi.zft` for the model `meritlx_hi`); the `ctex` files there hold the converted cars' pictures, which it
hands to the game. Log: `logs\carloader.log`. Delete a car's files from `mods\carloader` (its `zft` files and its `ctex`)
to get the game's car back; delete `carloader.dll` and the folder to remove the mod.

Cars converted with this version need the `carloader.dll` that comes with it (an older one does not hand the pictures to the game).

### Updates

Every time it starts, Czft looks for a newer release on GitHub. When there is one, the button at the top turns orange
("update to v…"): click it to download the release, check it against the SHA-256 GitHub gives for it, put it in and
start again. Your settings and files in `data` are kept.

### Limits

- Only the **look** of the car changes: handling, sound and wheels stay the game car's, and so does its collision
  body (so pick a car near your model's size).
- The model's pictures are carried over from **GTA V cars** only (glb, gltf and obj files come out in the game car's
  colours). The paint stays the game's paint so the garage can recolour it, so GTA V liveries are not carried; glass and
  lights use the game car's materials.
- Each converted car's pictures take the place of one livery picture of the game's (there are 24 places), so that
  livery shows your car's pictures when it is worn.
- 129 cars to choose from (sedans, coupes, SUVs, pickups, vans and more); no bikes.
- Game build 1.0.2.1 only. Tested in the game with VODKA; the other runners of the family load it the same way.
- Everything Czft writes stays in the `data` folder beside it (and a `Czft-backup` folder beside the game files when
  you install inside them).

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

The app's typeface is IBM Plex Sans Arabic, carried inside `Czft.exe` under the SIL Open Font License 1.1 (`app/fonts/OFL.txt`).
