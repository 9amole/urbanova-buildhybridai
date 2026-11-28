# نشر URBANOVA

الحزم مخصصة للـ backend الحالي `https://urbanova.runasp.net` والفرونت `https://urbanova-arch.vercel.app`.
مشروع الـ AI المنشور لا يحتاج أي تعديل أو إعادة نشر.

## 1. قاعدة البيانات قبل الـ backend

1. خذ نسخة احتياطية من قاعدة SQL الحالية على MonsterASP.
2. افتح قاعدة البيانات المستخدمة فعلياً في إعدادات الموقع، من SQL Server Management Studio أو أداة SQL المتاحة في الاستضافة.
3. نفّذ `database-update.sql` على هذه القاعدة. الملف مولّد من EF Core، ويتخطى الـ migrations المسجلة مسبقاً في `__EFMigrationsHistory`؛ لا تستخدمه على قاعدة لا تتطابق مع تاريخ migrations المشروع.
4. التحديث الجديد يضيف `ScientificProjectId` و`SyntheticData` إلى جدول `Projects`. لا يشغّل الملف تلقائياً عند رفع الموقع.

## 2. الـ backend على MonsterASP

1. احتفظ بنسخة من ملفات الموقع الحالية، خصوصاً `appsettings.Production.json` و`web.config` ومجلد `AppData`.
2. من إعدادات الموقع اختَر ASP.NET Core و**32-bit / x86**. الحزمة self-contained وتحتوي .NET 10 runtime.
3. الحزمة `urbanova-backend-monsterasp-win-x86.zip` تحتوي ملفات التطبيق مباشرة؛ ارفعها إلى جذر الموقع الذي يحتوي `web.config`، وليس داخل مجلد إضافي. استخدم Deploy from ZIP أو فكها محلياً وارفع محتوياتها بـ FTP.
4. قبل الاستبدال، قارِن إعدادات الإنتاج في الحزمة مع إعدادات الموقع الحالية. احتفظ بقيم قاعدة البيانات والبريد و`Jwt:Key` الموجودة على السيرفر إذا كانت مختلفة. يمكن ضبطها كـ environment variables على MonsterASP أيضاً. جسر الـ AI القديم موقوف في PR-1A ولا يحتاج أي مفتاح ربط.
5. لا توجد قيمة افتراضية لرابط `AiEngine:BaseUrl`؛ يُضبط من متغيّرات البيئة فقط عند إعادة تفعيل سطح قديم بقرار منفصل. الـ frontend origin هو `https://urbanova-arch.vercel.app`. الحزمة تعمل في `Production`، ولا تحتوي `appsettings.Local.json` أو إعدادات Development.
6. أثناء استبدال DLLs، أوقف الموقع من لوحة التحكم أو استخدم `app_offline.htm` مؤقتاً. احتفظ بمجلد `AppData` الموجود على السيرفر؛ لا تحذف uploads أو reports. أزل `app_offline.htm` بعد الرفع وأعد تشغيل الموقع.
7. افتح `https://urbanova.runasp.net/health/live` ثم `/health/ready`. المتوقع `Healthy`؛ الثاني يتحقق من SQL أيضاً. بعد نجاح الرفع احذف ملف ZIP من السيرفر حتى لا يبقى قابلاً للتحميل، مع الاحتفاظ بنسختك المحلية.

**إعداد البريد الحالي في ملفات المشروع هو `FileDrop`**: يحفظ الرسائل كملفات ولا يرسل بريد تحقق حقيقياً. لو السيرفر لديه SMTP بالفعل احتفظ بإعداداته؛ وإلا اضبط `Email__Provider=Smtp` و`Email__FromAddress` و`Email__Smtp__Host` و`Email__Smtp__Port` و`Email__Smtp__Username` و`Email__Smtp__Password` و`Email__Smtp__UseStartTls` بالقيم الفعلية.

حزمة الـ backend تحتوي إعدادات إنتاج خاصة بالمشروع؛ احتفظ بها كملف خاص، ولا ترفعها إلى مستودع عام أو Vercel.

## 3. الفرونت على Vercel

### الحزمة الجاهزة

1. فك `urbanova-frontend-vercel.zip` بالكامل، بما فيه مجلد `.vercel`.
2. شغّل `deploy-vercel.cmd` من جهاز عليه Node.js. سيطلب تسجيل الدخول عند الحاجة، ثم اختيار مشروع Vercel **الموجود بالفعل** والمرتبط بالدومين `urbanova-arch.vercel.app`. الربط المحلي القديم اسمه `urbanova`؛ تحقّق من الدومين في لوحة Vercel.
3. السكربت يربط المشروع ثم ينفّذ `npx --yes vercel@latest deploy --prebuilt --prod`. هذه الخطوة تنشر النسخة فعلياً عندما تشغّلها أنت.

### النشر من Git

استخدم `urbanova-frontend-source.zip` أو مجلد `Urbanova/frontend` الحالي. اختر Vite، والأوامر `npm ci` ثم `npm run build`، ومجلد الناتج `dist`، وNode.js 24.x. اضبط `VITE_API_URL=https://urbanova.runasp.net` لبيئة Production ثم اعمل Deploy. ملف `vercel.json` جاهز لمسارات الـ SPA. لا تحتاج رفع ZIP مباشرة من لوحة Vercel؛ استخدم Git أو السكربت السابق.

## 4. التحقق بعد النشر

سجّل الدخول وافتح لوحة المشاريع. أنشئ مشروعاً، ثم أعد تحميل الصفحة للتأكد من حفظه في SQL. افتح Setup، وحدّد الموقع والحدود وأكّدها، ثم جرّب رفع GeoJSON وقراءة readiness. البيانات الموجودة في قاعدة التطوير المحلية لا تنتقل تلقائياً إلى قاعدة الإنتاج.

## إعادة تجهيز الحزم

من جذر المشروع شغّل:

```powershell
powershell -ExecutionPolicy Bypass -File deploy/prepare-deployment.ps1 -OutputDirectory ../deployment-next
```

يلزم .NET SDK 10 وdotnet-ef وNode.js واعتماديات الفرونت (`npm ci`). السكربت يبني الملفات ويولّد SQL فقط؛ لا يطبّق migrations على السيرفر ولا ينشر تلقائياً.

المراجع: [MonsterASP: نشر ZIP](https://help.monsterasp.net/websites/deploy/zip-file) · [اختيار نوع التشغيل](https://help.monsterasp.net/websites/configuration/scripting) · [Vercel --prebuilt](https://vercel.com/docs/cli/deploy).
