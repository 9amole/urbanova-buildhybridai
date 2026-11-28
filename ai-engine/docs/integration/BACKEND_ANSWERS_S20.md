# رد على الـAI integration update (S20)

**From:** CTO / engine team · **To:** backend team · **Contract:** 2.0

---

## 1. الـbaseline الجديدة

فيه commits احدث من `8d42852`. ثبتوا دي:

```
Urbanoova/urbanova-1.1@8c0c0b05db5522ffc604b1eb984b240c6efd425c   (branch: main)
```

دي فيها **كل الـ10 routes live**: `analyse` (من `cd9f4ab`)، و`extract-plan`/`extract-rules` (من `0fdce25`)، و`ai/insights`/`ai/ask`/`ai/chat`/`ai/what-if`/`report` (من `8c0c0b0`). مفيش route بقى بيرجع `501`.

## 2. حالة الـblockers

| # | البند | الحالة في `8c0c0b0` |
|---|---|---|
| 1 | live `POST /internal/v2/analyse` | ✅ live. بيشغّل الـengine فعلا، والنتيجة مطابقة لنداء الـlibrary على نفس الـJSON (اتأكدنا بمقارنة live) |
| 2 | `409 job_running` | ✅ live |
| 3 | `429 rate_limited` | ⛔ مش هتطلع من `analyse` (قرار، شوف 5.6). لو ظهرت من اي route تعاملوها زي 503 |
| 4 | `503 busy` / `504 deadline` | ✅ live |
| 5 | الـ14-minute server deadline | ✅ live (`URBANOVA_ANALYSE_DEADLINE_S=840`) |
| 6 | disconnect cancellation | ✅ live، متوصلة بتنفيذ الـengine عند حدود الـmodules |
| 7 | الـartifact handoff | ✅ محدد. شوف 4 |
| 8 | الـtransfer protocol (size / SHA-256 / content type) | ✅ محدد. شوف 4 |
| 9 | الـDockerfile / runtime image | ✅ Step 7+8: `ghcr.io/urbanoova/urbanova-engine`، بتتبني وتتختبر من الـCI (شوف 6) |

الـcontract والـschemas والـOpenAPI والـexamples مفيهاش breaking change عن اللي ثبتوه (2.0). الاضافات الوحيدة:
- `filestore` check جديد في `/internal/ready`؛
- `module_timings` في الـlogs، و`timings.modules` في الـresponse بقت فيها ارقام حقيقية.

## 3. الـpaths اللي بقت live

| Route | Live؟ |
|---|---|
| `GET /internal/health` | ✅ |
| `GET /internal/ready` | ✅ (8 checks: tesseract، config، shape_model، output_dir، filestore، temp_disk، ai_providers، data_providers) |
| `POST /internal/v2/analyse` | ✅ |
| `POST /internal/v2/extract-plan`، `POST /internal/v2/extract-rules` | ✅ (Step 5). الـOCR ليه حد زمني 50 ثانية، والصفحات اللي متقريتش بتتقال في `pages_not_read` و`warnings` |
| `ai/insights`، `ai/ask`، `ai/chat`، `ai/what-if`، `report` | ✅ (Step 6). الـ`report` محتاج الـ`request` المخزن مع الـ`result` (منه الـsite والـdrawing والـrules) |

الـmock شغال لكل الـroutes زي ما هو، وصح جدا ان الـproduction client مش بيبعت `X-Mock-Scenario`.

## 4. الـartifact handoff والـstorage contract

**الـworkspace (ملك الـengine):**
- الـengine بيكتب الملفات بنفسه في الـbucket تحت `output_prefix` = `tenants/{tenant_id}/jobs/{job_id}/…`، **قبل** ما الـ200 يرجع.
- في `files[]` لكل ملف:
  - `path`: relative للـprefix، وهو نفس الـpath اللي الـ`result` بيشير له؛
  - `bytes`: الحجم؛
  - `sha256`: hex، 64 حرف؛
  - `media_type`.
- في S3 الـsha256 متخزن كمان في الـobject metadata (`x-amz-meta-sha256`).

**الـtransfer protocol (.NET تعمله):**
1. اقرا كل object من `output_prefix/path`.
2. اتحقق ان الحجم = `bytes` وان SHA-256 = `sha256`. لو مختلف: الـjob تفشل ingestion، **من غير retry للتحليل**، ويتسجل.
3. الـcontent type من `media_type` (مش من الامتداد).
4. اعمل copy للـcanonical B5 key، وخزن الـmapping من `path` للـ`artifactId`.

**القرارات:**
- **.NET هي صاحبة الـ`artifactId` والـcanonical keys** (`tenants/{tenantId}/projects/{projectId}/{kind}/{artifactId}.{extension}`). الـengine مش هيعرف ولا هيكتب الـcanonical keys خالص.
- **بعد ingestion ناجح .NET تمسح الـworkspace prefix** (`tenants/{tenant_id}/jobs/{job_id}/`).
- **الـsafety net:** lifecycle rule على الـbucket تمسح اي حاجة تحت `tenants/*/jobs/` اقدم من **7 ايام**، علشان اي workspace اتساب بالغلط.
- **الصلاحيات:** credentials الـengine تكتب تحت `tenants/` بس. credentials الـbackend تقرا وتمسح الـworkspace وتكتب الـcanonical keys وتعمل signed links.
- **لو الـjob وقفت** (deadline او disconnect او upload فشل)، الـengine بيمسح اي حاجة رفعها تحت الـprefix، فمفيش ملفات ناقصة بتتساب.

## 5. الاجابات على الـ8 اسئلة

1. **`tenant_id`:** ايوه، هو **نفس Tenant ID بتاع .NET** بيتبعت زي ما هو. الشرط بس `^[A-Za-z0-9_-]{1,64}$`، والـGUID بشرطات بيعدي. بيستخدم في 3 حاجات بس: الـcache isolation، والـlogs، والـ`output_prefix`.

2. **`artifactId` والـcanonical storage key:** **.NET**، زي ما اقترحت (شوف 4).

3. **`project_id`:** **مش مطلوب** في الـAI request، ويفضل .NET-only في الـstorage orchestration. الـenvelope strict، واي field زيادة بيرجع 422، فمتبعتوهوش.

4. **سياسة `partially_succeeded` و`failed` جوه HTTP 200:**
   - `succeeded` → `completed`.
   - `partially_succeeded` → `completed_with_warnings`. فيه modules `unavailable` او `partial`، والسبب في `designs[].modules[].reason` و`provider_failures`. اعرضوا الـwarnings للمستخدم والنتيجة صالحة.
   - `failed` (كل الـdesigns فشلت) → **terminal failure، من غير retry**. اعرضوا اسباب الـmodules. (لو السبب provider outage، ممكن المستخدم يعيد التشغيل يدويا بعدين.)
   - الـretry بيبقى على الـHTTP errors اللي في 5.6 بس، مش على اي `status` جوه 200.

5. **الـinput fingerprint:**
   - **المصدر:** الـengine. `result.input_fingerprint` = اول 16 hex من SHA-256 للـrequest JSON بعد شيل `request_id`، و`json.dumps(sort_keys=True)`.
   - **القرار: .NET متعيدش حسابه.** الـJSON serialization بتختلف بين اللغات (تنسيق الارقام والمسافات)، فاعادة الحساب هتفشل من غير سبب حقيقي.
   - **الاستخدام الصح:** خزنوه مع النتيجة واستخدموه كـidentity (نفس الـrequest = نفس الـfingerprint) للـdedup والـcomparison.
   - (في `cd9f4ab` الـservice بيبعت الـJSON للـengine **زي ما وصل بالظبط**، علشان الـfingerprint يطابق نداء الـlibrary.)

6. **سياسة الـretry:**
   - retry على **502 و503 و504 والـtimeouts/network errors بس**.
   - احترموا `Retry-After` (30 ثانية لـbusy/not_ready، 60 لـdeadline). لو مش موجود: 30 ثانية.
   - **محاولتين بالكتير** بعد الاولى (3 مرات اجمالا، ADR-003).
   - `409`: **متعملوش retry فوري**. سجلوه، والـlease بتاعتكم المفروض تمنعه اصلا. بعد 504 الـ`job_id` بيتحرر فورا، فالـretry بنفس الـid بيتقبل.
   - `429`: لو ظهرت، تعاملوها زي 503.
   - 400 و401 و413 و415 و422 و500: **من غير retry**.

7. **الـ14 دقيقة:**
   - **wall-clock للـjob كلها** (من اول ما الـrequest يتقبل)، مش لكل module.
   - بنشيك عليها عند حدود الـmodules وكمان كل 2 ثانية في الـroute. الـ504 بيرجع **فورا** اول ما الوقت يخلص.
   - الـmodule اللي كان شغال ساعتها بيكمل في الخلفية من غير ما يرفع اي حاجة، والـslot بتاعه بيفضل محجوز لحد ما يخلص فعلا (علشان مفيش overload).
   - الـworker بيستنى 15 دقيقة، يعني دقيقة margin.

8. **لما العميل يفصل:** **ايوه**:
   - الـservice بيشيك كل 2 ثانية؛
   - التنفيذ بيقف عند اول module boundary؛
   - مفيش ملفات بتترفع، واي حاجة اترفعت بتتمسح؛
   - الـworkspace المؤقت على الـengine بيتمسح؛
   - بيتسجل في الـlog كـ499، ومحدش بيستقبله.

## 6. تشغيل الـservice: الـDocker image

الـimage بتتبني وتتختبر وتتنشر من الـCI بتاعنا (`.github/workflows/ci.yml`)، مش من على laptop:
- **الاسم:** `ghcr.io/urbanoova/urbanova-engine`
- **الـtags:** `:sha-<commit>` مع كل push على `main` (ده اللي تعملوا بيه deploy، عشان تعرفوا انهي commit شغال)، و`:main` لآخر build، و`:v<version>` مع كل release tag.
- **قبل ما تتنشر** لازم تعدي: الـtests كلها، والـsecret scan، وsmoke test على الـcontainer نفسه وهو read-only (health، ready بـTesseract، analyse offline، OCR لـPDF متصور، الـreport بالعربي والانجليزي، والـkey الغلط بيترفض)، وvulnerability scan بيوقف على اي critical ليها fix.

```bash
docker run -d --name urbanova-engine -p 8080:8080 \
  --read-only --tmpfs /tmp -v urbanova-data:/var/lib/urbanova \
  --stop-timeout 130 \
  -e URBANOVA_SERVICE_KEYS="<key 32+ حرف، من الـsecret store، مش في chat>" \
  -e URBANOVA_FILESTORE=s3 -e URBANOVA_S3_BUCKET=urbanova-staging \
  -e URBANOVA_S3_REGION=... -e URBANOVA_S3_ENDPOINT=... \
  -e AWS_ACCESS_KEY_ID -e AWS_SECRET_ACCESS_KEY \
  ghcr.io/urbanoova/urbanova-engine:sha-<commit>
```

- الـcontainer بيشتغل بـuser `urbanova` (uid 10001)، والـcode مش ممكن يتغير. بيكتب بس في `/tmp` و`/var/lib/urbanova` (الـcaches)، فـ`--read-only` شغال وننصح بيه.
- الـimage فيها `URBANOVA_SERVICE_MODE=live` بالفعل. `mock` لسه موجود لو حبيتوا (`-e URBANOVA_SERVICE_MODE=mock`).
- الـreadiness probe: `GET /internal/ready` بالـkey. الـhealth check جوه الـimage على `/internal/health`.
- **الـstop timeout** لازم يكون اكبر من `URBANOVA_SHUTDOWN_GRACE_S` (default 120)، عشان كده `--stop-timeout 130`.
- باقي الـenv vars بالـdefaults في `docs/SERVICE.md`، واهمها `URBANOVA_SERVICE_MAX_ANALYSES=2` و`URBANOVA_ANALYSE_DEADLINE_S=840`.
- الـpackage على GHCR private؛ هنديكم read access على الـpackage ده.

الـservice **بيرفض يقوم** (exit 2) لو الـkeys مش صح او الـmode غلط او الـconfig بايظ، ومن غير ما يطبع الـkey.

لو محتاجين تشغلوه من غير Docker (dev): `pip install -r requirements.txt` (Python 3.11 وTesseract بـara وeng) وبعدين `python -m urbanova.service` بنفس الـenv vars.

## 7. الـtests

```bash
pytest tests/test_service_analyse.py   # 31 passed (live analyse، 409/503/504، disconnect، الـFileStore، الـcleanup)
pytest tests/test_service_extract.py   # 16 passed (live extract، الـOCR time budget، 413/415/422/503/504)
pytest tests/test_service_ai_report.py # 19 passed (AI live، fake provider، الـreport عربي وانجليزي)
pytest                                  # 587 passed (الريبو كله في 8c0c0b0)
```

## 8. حالة الحاجات اللي سألت عنها

- **الـoptimiser:** **الاتنين**، وده بيتقال صراحة. كل recommendation فيها optimised placement فيها `search`:
  - `mode: "capped"` معناها الـgrid اتكبرت عشان المساحة كبيرة، و`grid_step_used_m` اكبر من `grid_step_requested_m`؛
  - `"exhaustive"` معناها كل الـcandidates اتجربت.
  - الـexamples فيها الحالتين.
- **الـcache isolation:** ✅ per tenant. الـfolder اسمه hash للـtenant id، مش الـid نفسه. فيه 24 ساعة TTL، وsweep عند الـstartup وكل ساعة، و`URBANOVA_LLM_CACHE=off` لو عايزين تقفلوه. الـprovider cache (بيانات عامة) مشترك وله TTL لكل provider.
- **الـshape model:** ✅ الـsha256 بيتشيك **قبل** الـunpickling. اي byte متغير او hash ناقص او نسخة scikit-learn مختلفة يترفض، والنتيجة بتظهر في `/internal/ready`. والموديل نفسه مقفول اصلا.
- **الـprovider failure والـfallback evidence:** مش error. بيرجع 200 `partially_succeeded`:
  - الـmodule بيبقى `unavailable`، وفيه `reason` و`provider_failures`؛
  - كل request لـprovider (او cache hit) موجود في `result.provider_requests` من غير secrets؛
  - الـdatasets المستخدمة في `result.datasets`.

## 9. الخطة بعد `analyse` (الترتيب بس، من غير مواعيد)

1. **Step 5 (✅ في `0fdce25`):** `extract-plan` و`extract-rules` live.
   - قراية الـscans بالـOCR ليها حد زمني. الصفحات اللي متقريتش بتتقال صراحة في `pages_not_read` و`warnings`. **لازم تتعرض للمستخدم**: "متقريتش" غير "مفيش شروط".
   - مثال حقيقي: scan الـGazette (162 صفحة) رجع في 51 ثانية، اتقرا منه 37 صفحة، والباقي (38–162) اتقال انه متقريش.
2. **Step 6 (✅):** `insights` و`ask` و`chat` و`what-if` و`report` (PDF عربي وانجليزي) live. كل الـroutes بقت live، و`501` مبقتش بتطلع.
3. **Step 7+8 (✅):** الـDocker image (non-root، read-only، Tesseract `ara`)، والـCI (tests، secret scan، contract guard، smoke test على الـcontainer، Trivy) اللي بينشرها على `ghcr.io/urbanoova/urbanova-engine` بـ`:sha-<commit>` و`:main` و`:<tag>`.
4. **Step 9:** الـhand-over النهائي.

بعد كل step هنبعت: الـbranch، والـfull commit SHA، والـpaths اللي بقت live، ونتايج الـtests، واي config جديد.
