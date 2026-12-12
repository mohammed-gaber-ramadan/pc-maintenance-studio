using PcMaintenanceStudio.Core;

namespace PcMaintenanceStudio.Views;

public enum HelpBlockKind { Heading, Paragraph, Bullet }

public sealed record HelpBlock(HelpBlockKind Kind, string English, string Arabic)
{
    public string Text => Loc.IsArabic ? Arabic : English;
}

public sealed record HelpTopic(string Id, string Glyph, string TitleEnglish, string TitleArabic, IReadOnlyList<HelpBlock> Blocks)
{
    public string Title => Loc.IsArabic ? TitleArabic : TitleEnglish;
    public override string ToString() => Title;
}

/// <summary>The in-app user guide, in English and Arabic.</summary>
public static class HelpContent
{
    private static HelpBlock H(string en, string ar) => new(HelpBlockKind.Heading, en, ar);
    private static HelpBlock P(string en, string ar) => new(HelpBlockKind.Paragraph, en, ar);
    private static HelpBlock B(string en, string ar) => new(HelpBlockKind.Bullet, en, ar);

    public static IReadOnlyList<HelpTopic> Topics { get; } = new List<HelpTopic>
    {
        new("start", "", "Getting started", "البدء", new[]
        {
            P("PC Maintenance Studio helps you free up disk space and remove apps cleanly. Nothing is changed until you review it and confirm.",
              "يساعدك PC Maintenance Studio على تحرير مساحة القرص وإزالة التطبيقات بشكل نظيف. لا يتم تغيير أي شيء حتى تراجعه وتؤكده."),
            H("The sections", "الأقسام"),
            B("Dashboard – free space on the system drive, the number of installed apps, the Recycle Bin and recent activity.",
              "لوحة المعلومات – المساحة الحرة على قرص النظام، وعدد التطبيقات المثبتة، وسلة المحذوفات، والنشاط الأخير."),
            B("Storage – see what uses space on any drive or folder, and what grew since an earlier snapshot. Read-only.",
              "التخزين – اعرف ما يشغل المساحة على أي محرك أو مجلد، وما زاد منذ لقطة سابقة. للقراءة فقط."),
            B("Disk Cleanup – scan for temporary files, error reports and caches, then clean what you choose.",
              "تنظيف القرص – افحص الملفات المؤقتة وتقارير الأخطاء وذاكرة التخزين المؤقت، ثم نظّف ما تختاره."),
            B("Installed Apps – run an app's own uninstaller, then review what it left behind.",
              "التطبيقات المثبتة – شغّل برنامج إلغاء التثبيت الخاص بالتطبيق، ثم راجع ما تركه خلفه."),
            B("History – everything the app changed and how to get it back.",
              "السجل – كل ما غيّره التطبيق وكيفية استعادته."),
            B("Settings – theme, language and cleanup defaults.", "الإعدادات – المظهر واللغة وخيارات التنظيف الافتراضية."),
            H("Permissions", "الأذونات"),
            P("The app runs as a standard user. When a task needs administrator permission (for example cleaning the Windows Temp folder), Windows asks you once for that task only.",
              "يعمل التطبيق كمستخدم عادي. عندما تحتاج مهمة إلى إذن المسؤول (مثل تنظيف مجلد Temp الخاص بـ Windows)، يطلب Windows موافقتك مرة واحدة لتلك المهمة فقط."),
        }),
        new("storage", "", "What uses space and what grew", "ما يشغل المساحة وما زاد", new[]
        {
            P("Storage measures a drive or folder without changing anything. Choose a drive (or Choose a folder…) and select Scan. Folders appear as soon as they are measured; you can cancel and keep the results so far.",
              "يقيس «التخزين» محركًا أو مجلدًا دون تغيير أي شيء. اختر محركًا (أو «اختيار مجلد…») ثم «فحص». تظهر المجلدات فور قياسها، ويمكنك الإلغاء مع الاحتفاظ بالنتائج حتى تلك اللحظة."),
            H("Map, largest files and largest folders", "الخريطة وأكبر الملفات وأكبر المجلدات"),
            B("Map – each block's area is the space a folder uses. Click a block, or press Enter in the list, to open it; Backspace goes up.",
              "الخريطة – مساحة كل مربع تمثل ما يشغله المجلد. انقر مربعًا أو اضغط Enter في القائمة لفتحه؛ و Backspace للرجوع."),
            B("Largest files – filter by kind, size, age and name. Largest folders – filter by size and path.",
              "أكبر الملفات – صفِّ حسب النوع والحجم والعمر والاسم. أكبر المجلدات – صفِّ حسب الحجم والمسار."),
            B("When a folder belongs to a Disk Cleanup category, Review in Disk Cleanup opens that category so you can scan, review and confirm there. Storage never removes anything.",
              "عندما يتبع مجلد فئة في «تنظيف القرص»، يفتح «المراجعة في تنظيف القرص» تلك الفئة لتفحص وتراجع وتؤكد هناك. لا يحذف «التخزين» أي شيء."),
            H("Size on disk and size of files", "الحجم على القرص وحجم الملفات"),
            B("Space used on disk is what the files really take. It can be smaller than their size for compressed, sparse and cloud (OneDrive) files, and hard-linked data is counted once.",
              "المساحة على القرص هي ما تشغله الملفات فعلًا. قد تكون أصغر من حجمها للملفات المضغوطة والمتفرقة والسحابية (OneDrive)، وتُحسب البيانات ذات الروابط الثابتة مرة واحدة."),
            B("Cloud files are never downloaded to measure them. Junctions and links are never followed. Folders that can't be read are counted and listed as not readable.",
              "لا تُنزَّل الملفات السحابية لقياسها، ولا تُتبع نقاط الربط والروابط، وتُعرض المجلدات غير القابلة للقراءة دون حسابها."),
            H("Scheduled snapshots, alerts and reports", "اللقطات المجدولة والتنبيهات والتقارير"),
            P("In Settings you can turn on scheduled snapshots (off by default). Windows Task Scheduler then runs a read-only scan of the chosen drive daily or weekly for your account, keeps the newest snapshots, and shows an alert on the Dashboard when a folder or the drive grew more than the amount you chose. The same alert isn't repeated for a week unless the growth doubles. Turning it off removes the Windows task, and a scheduled start that still happens does nothing.",
              "يمكنك في الإعدادات تشغيل اللقطات المجدولة (متوقفة افتراضيًا). عندها يشغّل «برنامج جدولة المهام» فحصًا للقراءة فقط للمحرك المختار يوميًا أو أسبوعيًا لحسابك، ويحتفظ بأحدث اللقطات، ويعرض تنبيهًا في لوحة المعلومات عندما يزيد مجلد أو المحرك أكثر من المقدار الذي اخترته. لا يتكرر التنبيه نفسه خلال أسبوع ما لم تتضاعف الزيادة. يؤدي إيقافها إلى إزالة مهمة Windows، وأي تشغيل مجدول بعدها لا يفعل شيئًا."),
            P("On the Growth tab, Save report… writes the before-and-after comparison as a web page. In Settings, Create diagnostic report… shows a report for support with your name, computer name, e-mail addresses and profile folder replaced; you read it before saving and nothing is sent anywhere.",
              "في تبويب «الزيادة» يحفظ «حفظ التقرير…» مقارنة «قبل وبعد» كصفحة ويب. وفي الإعدادات يعرض «إنشاء تقرير تشخيص…» تقريرًا للدعم مع استبدال اسمك واسم الكمبيوتر وعناوين البريد ومجلد ملفك الشخصي؛ تقرؤه قبل الحفظ ولا يُرسل أي شيء."),
            H("Growth", "الزيادة"),
            P("Each complete scan can save a snapshot: folder sizes only, kept on this PC. On the Growth tab, compare two snapshots of the same drive to see which folders grew most, how much of the drive's change in free space they explain, and what is not accounted for and why.",
              "يمكن لكل فحص كامل حفظ لقطة: أحجام المجلدات فقط، محفوظة على هذا الكمبيوتر. في تبويب «الزيادة» قارن لقطتين للمحرك نفسه لمعرفة المجلدات الأكثر زيادة، وكم تفسر من تغير المساحة المتاحة، وما بقي دون تفسير ولماذا."),
        }),
        new("cleanup", "", "Freeing up space", "تحرير المساحة", new[]
        {
            H("1. Scan", "١. الفحص"),
            P("Choose Scan. Scanning only reads; nothing is removed. You can cancel at any time. Each category shows its exact location, how many items were found and their size.",
              "اختر «فحص». الفحص يقرأ فقط ولا يحذف أي شيء، ويمكنك الإلغاء في أي وقت. تعرض كل فئة موقعها الدقيق وعدد العناصر التي وُجدت وحجمها."),
            H("2. Choose what to clean", "٢. اختر ما تريد تنظيفه"),
            B("Tick or untick categories. Select all ticks every category; Select none clears them.",
              "حدّد الفئات أو ألغِ تحديدها. «تحديد الكل» يحدّد كل الفئات و«إلغاء التحديد» يمسحها."),
            B("Browser caches and Empty the Recycle Bin are never ticked for you. Browser categories contain cached web files only – never passwords, cookies, history or sign-ins.",
              "لا يتم تحديد ذاكرة المتصفحات المؤقتة ولا «إفراغ سلة المحذوفات» تلقائيًا أبدًا. فئات المتصفح تحتوي فقط على ملفات الويب المؤقتة – وليس كلمات المرور أو ملفات تعريف الارتباط أو السجل أو جلسات تسجيل الدخول."),
            B("Temporary files changed in the last 24 hours are kept because programs may still be using them.",
              "يتم الاحتفاظ بالملفات المؤقتة التي تغيّرت خلال آخر ٢٤ ساعة لأن البرامج قد لا تزال تستخدمها."),
            H("3. Choose how files are removed", "٣. اختر طريقة الإزالة"),
            B("Moving to Recycle Bin (recoverable) – the default. The space is freed when the Recycle Bin is emptied.",
              "النقل إلى سلة المحذوفات (قابل للاستعادة) – الخيار الافتراضي. تتحرر المساحة عند إفراغ سلة المحذوفات."),
            B("Deleting permanently – frees space immediately and cannot be undone.",
              "الحذف نهائيًا – يحرر المساحة فورًا ولا يمكن التراجع عنه."),
            H("4. Review the plan", "٤. راجع الخطة"),
            P("Choose Clean selected. A plan opens with every exact item, its size, how it will be removed and how to get it back. Items that changed or can't be cleaned now are listed with the reason and left alone. Untick anything you want to keep. Permanent deletion asks you to confirm that it can't be undone.",
              "اختر «تنظيف المحدد». تُفتح خطة تعرض كل عنصر بالضبط وحجمه وطريقة إزالته وكيفية استعادته. العناصر التي تغيّرت أو لا يمكن تنظيفها الآن تُعرض مع السبب وتُترك. ألغِ تحديد ما تريد الاحتفاظ به. يطلب الحذف النهائي تأكيدك أنه لا يمكن التراجع عنه."),
            P("The plan runs once. Every item is checked again just before it is removed, and each step is recorded. If the app or Windows stops in the middle, the next start reports what really happened and repeats nothing.",
              "تُنفَّذ الخطة مرة واحدة. يُفحص كل عنصر مرة أخرى قبل إزالته مباشرة، وتُسجَّل كل خطوة. إذا توقف التطبيق أو Windows في المنتصف، تعرض البداية التالية ما حدث فعلًا دون تكرار أي شيء."),
            H("5. Clean and read the results", "٥. نظّف واقرأ النتائج"),
            P("Choose Clean selected and read the confirmation. The results show the space freed, what went to the Recycle Bin, and every item that was skipped or failed with the reason. Drag the bar between the list and the results to resize them, or choose Hide results.",
              "اختر «تنظيف المحدد» واقرأ رسالة التأكيد. تعرض النتائج المساحة المحررة وما نُقل إلى سلة المحذوفات وكل عنصر تم تخطيه أو فشل مع السبب. اسحب الشريط بين القائمة والنتائج لتغيير حجمهما، أو اختر «إخفاء النتائج»."),
        }),
        new("apps", "", "Removing apps", "إزالة التطبيقات", new[]
        {
            P("Installed Apps lists desktop apps installed for all users and for you. Search by name or publisher, and sort by clicking a column header.",
              "تعرض «التطبيقات المثبتة» تطبيقات سطح المكتب المثبتة لجميع المستخدمين ولك. ابحث بالاسم أو الناشر، ورتّب بالنقر على عنوان العمود."),
            H("Uninstall", "إلغاء التثبيت"),
            B("Select the app. The panel at the bottom shows exactly which uninstaller will run.",
              "حدّد التطبيق. تعرض اللوحة في الأسفل برنامج إلغاء التثبيت الذي سيتم تشغيله بالضبط."),
            B("Choose Uninstall and confirm. The app's own uninstaller opens – follow its steps.",
              "اختر «إلغاء التثبيت» وأكّد. يفتح برنامج إلغاء التثبيت الخاص بالتطبيق – اتبع خطواته."),
            B("When it finishes you see the result: uninstalled, restart required, cancelled, still installed, or failed with its exit code.",
              "عند انتهائه ترى النتيجة: تم إلغاء التثبيت، أو يلزم إعادة التشغيل، أو أُلغي، أو لا يزال مثبتًا، أو فشل مع رمز الخروج."),
            B("Stop waiting stops watching the uninstaller; it does not close it.",
              "«التوقف عن الانتظار» يوقف مراقبة برنامج إلغاء التثبيت فقط ولا يغلقه."),
            P("Apps whose uninstall command can't be verified are not started. Use Open Windows Settings for those.",
              "التطبيقات التي لا يمكن التحقق من أمر إلغاء تثبيتها لا يتم تشغيلها. استخدم «فتح إعدادات Windows» لها."),
            H("Store apps", "تطبيقات المتجر"),
            P("The Store apps tab asks Windows which Microsoft Store and MSIX apps are registered for your account and shows their publisher, version and source. To uninstall or repair them, use Windows Settings.",
              "يستعلم تبويب «تطبيقات المتجر» من Windows عن تطبيقات Microsoft Store وMSIX المسجّلة لحسابك، ويعرض الناشر والإصدار والمصدر. لإلغاء تثبيت هذه التطبيقات أو إصلاحها، استخدم إعدادات Windows."),
            H("Updates", "التحديثات"),
            P("Check for updates asks WinGet (App Installer) which desktop apps have newer versions. Nothing is updated until you choose Update… on one row and confirm. Only updates that match exactly one installed app by name and version can run; the others are shown with the reason and stay read-only.",
              "يسأل «البحث عن تحديثات» WinGet (مثبت التطبيقات) عن تطبيقات سطح المكتب التي لها إصدارات أحدث. لا يُحدَّث أي شيء حتى تختار «تحديث…» في صف وتؤكد. لا تُشغَّل إلا التحديثات التي تطابق تطبيقًا مثبتًا واحدًا بالاسم والإصدار؛ وتُعرض البقية مع السبب للقراءة فقط."),
            B("You can cancel while the update downloads; once its installer starts, it finishes on its own and its result is shown.",
              "يمكنك الإلغاء أثناء تنزيل التحديث؛ بعد بدء المثبت يكمل وحده وتُعرض نتيجته."),
            B("Results: updated, updated – restart required, cancelled, no update applied, or not completed with the reason. Each update is recorded in History.",
              "النتائج: تم التحديث، أو تم مع لزوم إعادة التشغيل، أو أُلغي، أو لم يُطبَّق تحديث، أو لم يكتمل مع السبب. يُسجَّل كل تحديث في السجل."),
            B("If WinGet isn't installed or its source can't be reached, the tab says so; nothing else is affected.",
              "إذا لم يكن WinGet مثبتًا أو تعذر الوصول إلى مصدره، يوضح التبويب ذلك دون التأثير على أي شيء آخر."),
        }),
        new("leftovers", "", "Leftovers and backups", "البقايا والنسخ الاحتياطية", new[]
        {
            P("After a successful uninstall you can scan for leftovers. Only items that can be reliably tied to the app are offered:",
              "بعد نجاح إلغاء التثبيت يمكنك البحث عن البقايا. يتم عرض العناصر المرتبطة بالتطبيق بشكل موثوق فقط:"),
            B("its registered install folder and the folder of its uninstaller;", "مجلد التثبيت المسجل ومجلد برنامج إلغاء التثبيت؛"),
            B("folders, shortcuts and registry keys with exactly the app's name, or its publisher's folder or key containing exactly that name.",
              "المجلدات والاختصارات ومفاتيح السجل التي تحمل اسم التطبيق تمامًا، أو مجلد الناشر أو مفتاحه الذي يحتوي على هذا الاسم تمامًا."),
            P("Anything shared with another installed app, protected by Windows, too generic or reached through a link is listed under Found but not offered for removal, with the reason.",
              "أي شيء مشترك مع تطبيق مثبت آخر أو محمي من Windows أو عام جدًا أو يتم الوصول إليه عبر ارتباط يظهر ضمن «عناصر موجودة لكنها غير معروضة للإزالة» مع السبب."),
            H("Removing", "الإزالة"),
            P("Nothing is ticked for you. Files and folders go to the Recycle Bin. Each registry key is saved to a .reg backup first and is removed only if the backup succeeded.",
              "لا يتم تحديد أي شيء تلقائيًا. تُنقل الملفات والمجلدات إلى سلة المحذوفات. يُحفظ كل مفتاح سجل أولاً في نسخة احتياطية ‎.reg‎ ولا يُزال إلا إذا نجح النسخ الاحتياطي."),
        }),
        new("history", "", "History and recovery", "السجل والاستعادة", new[]
        {
            P("History lists every cleanup, uninstall and leftover removal with its details.",
              "يعرض السجل كل عملية تنظيف وإلغاء تثبيت وإزالة بقايا مع تفاصيلها."),
            B("Moved to Recycle Bin – select the file and choose Restore selected file, or Restore all recycled items. Items go back to where they were; nothing is overwritten.",
              "نُقل إلى سلة المحذوفات – حدّد الملف واختر «استعادة الملف المحدد»، أو «استعادة كل العناصر المعاد تدويرها». تعود العناصر إلى أماكنها دون استبدال أي شيء."),
            B("Interrupted cleanup – a cleanup that stopped in the middle (the app closed or Windows restarted) is listed with each item's real state. Nothing is repeated.",
              "تنظيف مُقاطَع – يُعرض التنظيف الذي توقف في المنتصف (أُغلق التطبيق أو أُعيد تشغيل Windows) مع الحالة الفعلية لكل عنصر. لا يتكرر أي شيء."),
            B("Backed up, then removed – select the registry key and choose Restore selected registry key.",
              "نُسخ احتياطيًا ثم أُزيل – حدّد مفتاح السجل واختر «استعادة مفتاح السجل المحدد»."),
            B("Deleted permanently – cannot be restored.", "حُذف نهائيًا – لا يمكن استعادته."),
            P("Clear history empties the list only. Registry backups and the Recycle Bin are not touched.",
              "«مسح السجل» يفرغ القائمة فقط. لا يتم المساس بالنسخ الاحتياطية للسجل ولا بسلة المحذوفات."),
        }),
        new("safety", "", "How your files are protected", "كيف تتم حماية ملفاتك", new[]
        {
            B("Each category may only touch its own folders. Paths are checked and made exact before anything happens.",
              "يمكن لكل فئة الوصول إلى مجلداتها فقط. يتم التحقق من المسارات وضبطها بدقة قبل أي إجراء."),
            B("Junctions and symbolic links are never followed, so a link can't redirect a cleanup to other files.",
              "لا يتم تتبع نقاط الوصل والارتباطات الرمزية أبدًا، لذلك لا يمكن لارتباط أن يوجّه التنظيف إلى ملفات أخرى."),
            B("Windows system folders and shared folders are never removed.", "لا تتم إزالة مجلدات نظام Windows والمجلدات المشتركة أبدًا."),
            B("Files that are in use, read-only, system files or changed since the scan are skipped and listed.",
              "يتم تخطي الملفات المستخدمة أو للقراءة فقط أو ملفات النظام أو التي تغيّرت منذ الفحص، وتُعرض في القائمة."),
            B("Every item is checked again immediately before it is removed.", "يتم فحص كل عنصر مرة أخرى قبل إزالته مباشرة."),
            B("General registry cleaning and forced uninstalls are not part of this app.", "تنظيف السجل العام وإلغاء التثبيت القسري ليسا جزءًا من هذا التطبيق."),
        }),
        new("settings", "", "Settings, themes and language", "الإعدادات والمظهر واللغة", new[]
        {
            B("Appearance – Use Windows setting, Light or Dark. Applies immediately.", "المظهر – استخدام إعداد Windows أو فاتح أو داكن. يُطبّق فورًا."),
            B("Language – English or Arabic. The window reopens in the chosen language; Arabic uses a right-to-left layout.",
              "اللغة – الإنجليزية أو العربية. تُعاد فتح النافذة باللغة المختارة؛ وتستخدم العربية تخطيطًا من اليمين إلى اليسار."),
            B("Disk Cleanup – the default way files are removed, and whether a scan starts when you open Disk Cleanup.",
              "تنظيف القرص – طريقة الإزالة الافتراضية، وما إذا كان الفحص يبدأ عند فتح «تنظيف القرص»."),
            B("Data and backups – open the folder with history, settings and registry backups.",
              "البيانات والنسخ الاحتياطية – افتح المجلد الذي يحتوي على السجل والإعدادات والنسخ الاحتياطية للسجل."),
        }),
        new("keys", "", "Keyboard shortcuts", "اختصارات لوحة المفاتيح", new[]
        {
            B("Ctrl+1 to Ctrl+7 – Dashboard, Storage, Disk Cleanup, Installed Apps, History, Settings, Help.",
              "Ctrl+1 إلى Ctrl+7 – لوحة المعلومات، التخزين، تنظيف القرص، التطبيقات المثبتة، السجل، الإعدادات، المساعدة."),
            B("Storage map – Enter opens the selected folder, Backspace goes up one folder.",
              "خريطة التخزين – Enter يفتح المجلد المحدد، و Backspace يرجع مجلدًا للأعلى."),
            B("F1 – open this help guide.", "F1 – فتح دليل المساعدة هذا."),
            B("Tab and Shift+Tab – move between controls; arrow keys move between rows.",
              "Tab و Shift+Tab – التنقل بين عناصر التحكم؛ وتنقل مفاتيح الأسهم بين الصفوف."),
            B("Space – tick or untick the focused check box.", "مسافة – تحديد مربع الاختيار المحدد أو إلغاء تحديده."),
            B("Alt + underlined letter – press that button (for example Alt+S for Scan).",
              "Alt + الحرف المسطّر – الضغط على ذلك الزر (مثل Alt+S للفحص في الواجهة الإنجليزية)."),
        }),
        new("faq", "", "Questions and troubleshooting", "أسئلة وحل المشكلات", new[]
        {
            H("Why were some files skipped?", "لماذا تم تخطي بعض الملفات؟"),
            P("They were in use, read-only, changed since the scan, or needed administrator permission. Close the programs using them and scan again.",
              "كانت قيد الاستخدام أو للقراءة فقط أو تغيّرت منذ الفحص أو تحتاج إلى إذن المسؤول. أغلق البرامج التي تستخدمها ثم افحص مرة أخرى."),
            H("I cleaned files but free space didn't change.", "نظّفت الملفات لكن المساحة الحرة لم تتغير."),
            P("Files moved to the Recycle Bin still use space until the Recycle Bin is emptied. Choose Deleting permanently, or empty the Recycle Bin, to free the space now.",
              "الملفات المنقولة إلى سلة المحذوفات تظل تشغل مساحة حتى يتم إفراغ السلة. اختر «الحذف نهائيًا» أو أفرغ سلة المحذوفات لتحرير المساحة الآن."),
            H("The uninstaller finished but the app is still listed.", "انتهى برنامج إلغاء التثبيت لكن التطبيق لا يزال في القائمة."),
            P("It may have been cancelled or may finish after a restart. Restart Windows if asked, then choose Refresh.",
              "ربما تم إلغاؤه أو سيكتمل بعد إعادة التشغيل. أعد تشغيل Windows إذا طُلب منك ذلك، ثم اختر «تحديث»."),
            H("How do I undo a leftover removal?", "كيف أتراجع عن إزالة البقايا؟"),
            P("Open History, select the entry, then restore files from the Recycle Bin or restore registry keys from their backups.",
              "افتح السجل وحدّد الإدخال، ثم استعد الملفات من سلة المحذوفات أو استعد مفاتيح السجل من نسخها الاحتياطية."),
        }),
    };
}
