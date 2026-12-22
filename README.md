# ANIR PC

لوحة تحكم عربية أو إنجليزية لويندوز 10 (بناء 19041 أو أحدث) وويندوز 11، على معالج x64. الوضع الداكن هو الافتراضي، وتقدر تغيّر اللغة والمظهر من الإعدادات. ثبّت البرنامج في المكان الافتراضي علشان تعريف الشبكة يشتغل. البرنامج بيطلب صلاحيات المسؤول من ويندوز؛ لو رفضت، هيفتح للعرض فقط وفيه زر لإعادة التشغيل كمسؤول.

- **العمليات:** اعرض عمليات النظام والبرامج. علّق أو استأنف أو أنهِ عمليات البرامج في جلستك. العمليات المحمية وحسابات المستخدمين الآخرين للعرض فقط. اقفل البرنامج عادي علشان يستأنف اللي علّقه.
- **حظر التطبيقات:** ابحث في البرامج والاختصارات والعمليات وحزم ويندوز، أو اختار ملف تشغيل. الحظر في الاتجاهين عن طريق جدار حماية ويندوز. القواعد بتفضل بعد إعادة التشغيل؛ إلغاء الحظر يشيل قواعد ANIR PC فقط. مكوّنات النظام المشتركة والحساسة بتظهر في القائمة بس مش كلها قابلة للحظر. لو التطبيق بيستخدم ملف وسيط أو يشتغل خارج حاوية الحزمة، اختار ملف التشغيل المسؤول عن الاتصال.
- **التطبيقات:** افتح أداة إزالة برنامج سطح المكتب من حساب المستخدم العادي، أو أزل حزمة ويندوز قابلة للإزالة من حساب حالي أو كل الحسابات الحالية. مفيش تجاوز لحماية النظام أو إزالة النسخة المجهزة للحسابات الجديدة. قبل إزالة ANIR PC، الغِ حظره للتطبيقات لو مش عايز القواعد تفضل في جدار الحماية.
- **سرعة الشبكة:** حد مشترك للتنزيل وحد مختلف للرفع. لكل اتجاه اختار من 100 إلى 30000 كيلوبايت/ث، أو اختار بلا حد. 1000 كيلوبايت/ث = 1 ميجابايت/ث. خدمة **ANIR PC Network** تبدأ مع ويندوز وتقرأ الإعدادات المحفوظة، حتى لو قفلت النافذة. لو الخدمة أو تعريف WinDivert مش شغّال، الشاشة تفرّق بين الحد المحفوظ والحد المطبّق. العداد يفرّق بين سرعة الكارت والحركة اللي مرّت من الحد.

الحد بيطبّق على حركة البيانات العادية اللي بتعدّي من مسار الشبكة في ويندوز. التنزيل مش سقف على عدّاد الراوتر أو شركة الإنترنت: البيانات ممكن تكون وصلت للكارت قبل الحد. حركة التحكم مثل DNS وDHCP وICMP، وTCP بدون بيانات، والاتصال المحلي، والحزم المعاد حقنها مستثناة. بعض برامج الـ VPN أو تعريفات الشبكة ممكن تغيّر المسار. مسؤول ويندوز يقدر يوقف الخدمة أو يعدّل الإعدادات. ما تطفّيش حماية ويندوز لو منع التعريف.

## English

ANIR PC is a Windows 10/11 x64 control panel. Choose English or Arabic and dark or light from Settings. Windows prompts for administrator access; if declined, the app opens read-only with a retry button. Program icons and a searchable app catalog are available in the process, firewall and installed-app views. Firewall blocks survive restarts; remove them before uninstalling ANIR PC if you do not want them kept. Core Windows components remain protected.

Set separate shared download and upload limits from 100 to 30,000 KB/s, or unlimited. The **ANIR PC Network** Windows service starts automatically, restores saved limits and runs after the window closes. Windows adapter totals are separate from the traffic measured by WinDivert. The cap applies to ordinary traffic passing through the Windows network stack, not the router or ISP's usage. Traffic from some VPN or kernel paths and control packets may be excluded. Do not disable Windows protections if the driver cannot start.

## Build and checks

Run `powershell -File scripts/build-installer.ps1` on Windows x64 with the .NET SDK and .NET Framework 4.8 targeting pack. The build fetches pinned upstream WinDivert and Inno Setup assets and verifies their hashes and the driver signature. The app and installer themselves are not signed.

CI installs the app on a disposable Windows VM, checks process control, firewall rules, application discovery, service persistence on service restart and metered traffic in both directions. As part of the opt-in CI test only, it downloads public files and sends only synthetic zero-filled payloads to a public speed test endpoint. The installed app never initiates that test on normal launch and does not send telemetry. Windows keeps control of the language of system dialogs, including UAC and the file picker.

WinDivert 2.2.2 is dynamically loaded and unchanged, distributed under its LGPLv3 option. [Upstream source and corresponding version](https://github.com/basil00/WinDivert/tree/v2.2.2) and [release](https://github.com/basil00/WinDivert/releases/tag/v2.2.2). Its license and notice are included in the installer, and the matching source is a separate release asset. An administrator can replace the library with an interface-compatible version, and Windows independently enforces driver signing. No WinDivert code is embedded in the ANIR PC executable.
