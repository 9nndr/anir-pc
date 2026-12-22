# ANIR PC

لوحة تحكم عربية لنظام ويندوز 10 (بناء 19041 أو أحدث) وويندوز 11، على معالج x64. بتحتاج صلاحيات المسؤول. البرنامج بيشتغل محليًا من غير حساب أو إرسال بيانات. حمّل ملف التثبيت من قسم الإصدارات. ثبّته في المكان الافتراضي علشان تعريف التنزيل يشتغل.

- **العمليات:** اعرض عمليات النظام والبرامج. علّق أو استأنف أو أنهِ عمليات البرامج في جلستك. العمليات المحمية وحسابات المستخدمين الآخرين للعرض فقط. اقفل البرنامج عادي علشان يستأنف اللي علّقه قبل ما يخرج.
- **حظر التطبيقات:** اختار ملف التشغيل. البرنامج بيضيف قاعدتين لجدار حماية ويندوز، للاتجاهين، وبيشيل قواعده فقط عند إلغاء الحظر. الحظر يفضل بعد إعادة التشغيل. البرامج اللي بتستخدم برنامج وسيط أو خدمة مختلفة ممكن تحتاج تحديد الملف المسؤول عن الاتصال، مش ملف الاختصار.
- **التطبيقات:** شغّل أداة إزالة برامج سطح المكتب من حساب المستخدم العادي، أو أزل حزم ويندوز القابلة للإزالة من الحساب الحالي أو من الحسابات الحالية كلها. بعض أدوات الإزالة بتحتاج الإعدادات. مفيش تجاوز لحماية النظام، ومفيش مسح يدوي لملفات النظام أو إزالة النسخة المجهزة للحسابات الجديدة.
- **التنزيل:** حد واحد على مجموع حركة التنزيل اللي ويندوز بيوصلها للتطبيقات عبر مسار الشبكة المعتاد. اختار من 100 إلى 30000 كيلوبايت/ث، أو شيل الحد. مثال: 1000 كيلوبايت/ث = 1 ميجابايت/ث. الحد بيشتغل طول ما البرنامج مفتوح. البيانات ممكن تكون وصلت للكارت قبل ما البرنامج يبطّأ تسليمها؛ التنزيلات العادية بتتأثر، لكن الحد مش عدّاد استهلاك عند شركة الإنترنت. حركة التحكم (زي DNS وDHCP، وTCP بدون بيانات وICMP)، الاتصال المحلي، والحزم المعاد حقنها مستثناة. بعض برامج الـ VPN والفلترة ممكن تغيّر المسار. الحركة الزيادة اللي ما ينفعش تتخزن بتتسقط. برنامج الحماية أو سياسة ويندوز ممكن تمنع تحميل التعريف؛ ما تطفّيش الحماية علشانه.
- **الإرسال:** سقف مختلف باستخدام Windows QoS لكل حركة مطابقة، وقد تتقدّم عليه سياسة أخرى. حالة حفظ السياسة غير حالة تفعيلها. قبل إزالة ANIR PC امسح حد الإرسال وقواعد حظر التطبيقات من الشاشات لو مش عايزهم يفضلوا في إعدادات ويندوز.
- **العدادات:** سرعة الاستقبال والإرسال الفعلية لكارت الشبكة المختار. العداد الثالث بيعرض سرعة الحركة اللي مرّت من حد التنزيل، على مستوى الجهاز كله. الأرقام بالبايت في الثانية (الوحدات العشرية).

## Build

Run `powershell -File scripts/build-installer.ps1` on Windows x64 with the .NET SDK and .NET Framework 4.8 targeting pack. The script fetches pinned upstream WinDivert and Inno Setup release assets and checks their archive hashes and the driver signature. The installer and application themselves are not signed. Do not change Windows protection settings to run them.

The Windows workflow builds and installs the program in a disposable Windows VM. It checks process control, readback of app-owned firewall rules, application enumeration, and QoS policy readback. The inbound integration test measures two simultaneous downloads at two settings when the runner permits the driver. It prints the real readings or reports the check as unverified. It does not uninstall system packages on the runner.

WinDivert 2.2.2 is dynamically loaded and unchanged, distributed under its LGPLv3 option. [Upstream source and corresponding version](https://github.com/basil00/WinDivert/tree/v2.2.2) and [release](https://github.com/basil00/WinDivert/releases/tag/v2.2.2). Its license and notice are included in the installer. An administrator can replace the library with an interface-compatible version, and Windows independently enforces driver signing. No WinDivert code is embedded in the ANIR PC executable.
