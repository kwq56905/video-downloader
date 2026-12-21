# Video Downloader (IDM style) + Online Admin Panel

## Structure
- `app/` — Windows GUI app (C# WinForms, IDM-style window: Add URL, download list,
  progress, speed, pause/resume, categories). Builds to `VideoDownloader.exe`.
- `docs/` — Admin panel page. This is what GitHub Pages hosts online.
- `backend/` — License API (Cloudflare Worker + KV). Codes, device binding,
  plans (1 Day Test / 6 Months / 1 Year), revoke / reset device / extend.
- `.github/workflows/build.yml` — GitHub par exe auto-build karne ke liye.

## Important: GitHub akela kaafi nahi hai
GitHub Pages sirf static page host karta hai — wahan codes save/check nahi ho sakte,
aur admin password bhi wahan chhup nahi sakta. Is liye:
- **Panel ka page** GitHub Pages par online hoga.
- **Codes wala backend** Cloudflare Worker (free) par chalega.
Panel dono ko jod deta hai. Customer ki app bhi usi backend se code check karegi.

## Step 1: Backend online karo (Cloudflare, free)
1. cloudflare.com par free account banao.
2. Workers & Pages → Create → Worker banao, naam: `video-downloader-license`
3. Worker ka code delete karke `backend/worker.js` ka poora code paste karo, Deploy karo.
4. Storage & Databases → KV → namespace banao, naam: `LICENSES`
5. Worker → Settings → Bindings → KV namespace binding add karo:
   Variable name `LICENSES`, namespace wohi jo banaya.
6. Worker → Settings → Variables and Secrets mein ye secrets add karo:
   - `ADMIN_PASSWORD` = apna mazboot admin password
   - `TOKEN_SECRET` = koi lambi random text
7. Worker ka URL copy karo, maslan:
   `https://video-downloader-license.TUMHARA-NAAM.workers.dev`

## Step 2: Panel GitHub par online karo
1. GitHub par naya repository banao, maslan `video-downloader`.
2. Is poore folder ki files repo mein upload karo.
3. Repo → Settings → Pages → Source: **Deploy from a branch**,
   Branch: `main`, Folder: `/docs` → Save.
4. Thodi dair mein panel online hoga:
   `https://TUMHARA-USERNAME.github.io/video-downloader/`
5. Panel kholo, Worker URL + admin password daalo, Login karo.
6. Plan choose karke **Generate code** dabao, code customer ko bhej do.

## Step 3: Exe banao
Do tareeqay hain:
- **GitHub se:** Repo → Actions → "Build VideoDownloader.exe" → Run workflow.
  Build khatam ho to artifact `VideoDownloader` download karo.
- **Apne PC se:** .NET 8 SDK install karke:
  `dotnet publish app -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`

## Step 4: Customer ko do
Customer ko sirf ye do:
- `VideoDownloader.exe`
- `config.txt` — is mein apna Worker URL likho:
  `server_url=https://video-downloader-license.TUMHARA-NAAM.workers.dev`

Customer app kholega, code daalega, activate ho jayega.
Har code sirf **ek PC** par chalega. Dusri PC par wahi code reject hoga.
Subscription pehli activation se shuru hota hai.

## Notes
- Server na mile to app 3 din offline grace mein chalti hai.
- Windows SmartScreen warning de to: More info → Run anyway.
- Netflix/Prime jaisi DRM-protected videos download nahi hongi.
- Sirf wohi videos download karo jin ki permission ho.
