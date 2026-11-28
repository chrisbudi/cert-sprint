# Cert Sprint

Web app personal untuk tracking belajar sertifikasi, sprint coding harian, dan progres branding LinkedIn.
Skornya mereplikasi rumus workbook "Sertifikasi Gratis Worth Dipelajari" (Skor Worth, Skor LinkedIn, Estimasi Skor Profil dengan kurva diminishing return).

**Fitur**
- **Dashboard:**
  - Skor profil sekarang vs target bulan ini, dan progress jam mingguan.
  - Quick Log: input jam atau pakai stopwatch.
  - Task hari ini & besok, dengan 1-klik reschedule ke hari Buffer.
  - Top 5 "Ambil sekarang".
- **Master Sertifikasi:**
  - Search & filter (Gratis/Berbayar, Kategori, Provider, Status, Prioritas).
  - Prioritas P1 Kebut / P2 Berikutnya / P3 Nanti: urutan teratas di list dan Top 5 dashboard.
  - Ubah status 1-klik.
  - Modal tambah/edit.
- **Roadmap & LinkedIn:** accordion per bulan, checklist Headline / Post / GitHub, daftar voucher & sponsor.
- **Settings & Sync:**
  - Ubah bobot skor dan toggle kebijakan Oracle gratis.
  - Import `.xlsx` (upsert, aman diulang) dan export backup `.xlsx`.
- **API bulk** `POST /api/certs/bulk` untuk mengisi data dari AI atau script.

**Stack:** .NET 8 Minimal API + EF Core (Pomelo) + ClosedXML · Vue 3 + Vite + Tailwind/DaisyUI · MariaDB 11 · Caddy (reverse proxy lokal).
Berjalan sebagai container `app` (API + SPA di `wwwroot`), `db` (MariaDB), dan `proxy` (Caddy).

> File workbook `.xlsx` berisi data pribadi, jadi **tidak termasuk di repo**. Siapkan workbook sendiri dengan sheet `Daftar Worth`, `Rencana Bulanan`, `Sprint Harian`, `Rencana LinkedIn`, `Voucher & Sponsor`, `Sudah Tidak Berlaku`, `Skor Profil`, `Cara`. Header kolomnya dicocokkan berdasarkan teks; lihat `backend/CertSprint.Api/Services/ExcelImport.cs`. Cara lain: jalankan app kosong, tambah data lewat UI atau API, lalu Export untuk mendapat template.

## Jalankan lokal
```bash
cp .env.example .env        # lalu isi APP_PASSWORD, DB_PASSWORD, DB_ROOT_PASSWORD
docker compose up -d --build
# buka http://localhost:8787 → login → Settings → Import file .xlsx
```
Migrasi DB jalan otomatis saat app start.

Frontend dev (hot reload, request /api di-proxy ke :8787): `cd frontend && npm i && npm run dev`.

## Jalan terus di lokal (Windows + Docker Desktop)
- Container pakai `restart: unless-stopped`, jadi ikut nyala setiap Docker Desktop jalan.
- Docker Desktop → Settings → General → **Start Docker Desktop when you sign in** harus aktif (`AutoStart: true`).
- App tetap jalan selama PC menyala. Kalau PC sleep, app ikut berhenti; atur Windows Power → Sleep = Never kalau perlu.
- MariaDB bisa diakses dari PC ini di `127.0.0.1:${DB_PORT}` (default 3307, user/password dari `.env`) untuk DBeaver/HeidiSQL. Port ini tidak dibuka ke jaringan.
- Akses tanpa port: **http://cert-sprint.local**. Alurnya: hosts Windows `127.0.0.2 cert-sprint.local`, lalu portproxy Windows `127.0.0.2:80` ke Caddy `127.0.0.1:8880`, lalu Caddy routing berdasarkan host ke `app:8080`. App lain cukup ditambah sebagai blok host baru di `Caddyfile`, lalu `docker compose exec proxy caddy reload --config /etc/caddy/Caddyfile`.
  Setup sekali (PowerShell admin):
  ```
  netsh interface portproxy add v4tov4 listenaddress=127.0.0.2 listenport=80 connectaddress=127.0.0.1 connectport=8880
  Add-Content C:\Windows\System32\drivers\etc\hosts "127.0.0.2 cert-sprint.local"
  ```
- Matikan app: `docker compose stop`. Nyalakan lagi: `docker compose start`. Hindari `docker compose down -v` karena menghapus data DB.

## Deploy ke OCI (Ubuntu / Oracle Linux, amd64 atau Ampere arm64)
1. Install Docker:
   ```bash
   curl -fsSL https://get.docker.com | sh && sudo usermod -aG docker $USER   # logout/login sekali
   ```
2. `git clone` ke VM, lalu `cp .env.example .env`, isi password yang kuat, dan set `APP_BIND=0.0.0.0` serta `APP_PORT=8080` (container `proxy` boleh dihapus di server).
3. `docker compose up -d --build`. Di Ampere, image di-build native untuk arm64.
4. Buka port di **2 tempat**:
   - **OCI Console**: VCN → Security List (atau NSG) → Add Ingress Rule: Source `0.0.0.0/0`, TCP, port `8080`.
   - **Firewall di VM**:
     - Ubuntu image OCI (iptables):
       ```bash
       sudo iptables -I INPUT 6 -m state --state NEW -p tcp --dport 8080 -j ACCEPT
       sudo netfilter-persistent save
       ```
     - Oracle Linux (firewalld):
       ```bash
       sudo firewall-cmd --permanent --add-port=8080/tcp && sudo firewall-cmd --reload
       ```
5. Disarankan: pasang HTTPS di depannya (mis. Caddy `caddy reverse-proxy --from domainmu.com --to :8080`), karena password dikirim lewat header.

### Build image multi-arch (opsional, untuk push ke registry)
```bash
docker buildx create --use --name multi 2>/dev/null || docker buildx use multi
docker buildx build --platform linux/amd64,linux/arm64 -t <registry>/cert-sprint:latest --push .
```

### Backup
- Dari UI: Settings → Export backup .xlsx (bisa di-import ulang).
- Dump DB: `docker compose exec db sh -c 'mariadb-dump -u root -p"$MARIADB_ROOT_PASSWORD" certsprint' > backup.sql`

## API
Semua endpoint `/api/*` (kecuali `/api/health`) butuh header `X-App-Password`.

| Method | Path | Fungsi |
|---|---|---|
| GET | `/api/dashboard` | skor sekarang vs target, jam minggu ini, sprint hari ini/besok, Top 5 |
| POST | `/api/log` | `{certificationId, hours}` tambah jam, status Belum → InProgress |
| GET/POST | `/api/certs` | list (sudah dengan skor) / tambah |
| PUT/DELETE | `/api/certs/{id}` | edit / hapus |
| POST | `/api/certs/{id}/next-status` | Belum → InProgress → Done |
| POST | `/api/certs/bulk` | upsert banyak sertifikasi sekaligus berdasarkan `name` (untuk AI/script) |
| GET | `/api/sprints` · PUT `/api/sprints/{id}` | sprint harian |
| POST | `/api/sprints/{id}/reschedule` | pindahkan task ke hari Buffer terdekat |
| POST | `/api/sprints/bulk` | upsert sprint per tanggal `[{date, targetHours, taskSummary, linkedInAction?, notes?, status?}]` |
| GET | `/api/roadmap` | per bulan: item, target skor, checklist LinkedIn, voucher |
| PUT | `/api/plans/{id}` · `/api/linkedin/{id}` · `/api/vouchers/{id}` | skip item / checklist / status voucher |
| GET/PUT | `/api/config` | bobot skor & `IsOracleFree` |
| POST | `/api/import/excel` | multipart field `file` (.xlsx), upsert, aman diulang |
| GET | `/api/export/excel` | backup .xlsx |

### Mengisi data dari AI
AI (atau script) cukup kirim JSON ke `/api/certs/bulk`. Nama yang sudah ada di-update, yang baru dibuat, dan jam yang sudah di-log tidak disentuh:
```bash
curl -X POST http://HOST:8080/api/certs/bulk \
  -H "X-App-Password: $APP_PASSWORD" -H "Content-Type: application/json" \
  -d '[{"name":"Contoh Cert","category":"AI – Umum","provider":"Vendor","url":"https://example.com",
        "credentialType":"Badge","costText":"Gratis","costFactor":1,"estimatedHours":4,
        "credentialValue":3,"relevance":4,"expiryRisk":1,"recruiterDemand":3,"verificationFactor":0.6,
        "status":"Belum","priority":1,"whyWorth":"…","notes":"…"}]'
```
Batas nilai: credentialValue/relevance/recruiterDemand 1–5, expiryRisk 0–5, costFactor & verificationFactor 0–1, estimatedHours > 0, status salah satu dari `Belum|InProgress|Done|Skipped|Retired`, priority 0–3 (opsional; kalau tidak dikirim, nilai lama dipertahankan).

Kepemilikan data saat re-import Excel: `Priority` dan rencana dari API (`IsManual`) tetap aman. **Sprint Harian ditimpa per tanggal** oleh isi sheet, jadi kalau sprint diubah di app, Export dulu dan pakai file hasil export sebagai master.
Data lain (rencana bulanan, sprint, LinkedIn, voucher) bisa diisi AI lewat file .xlsx dengan format sheet yang sama, lalu `POST /api/import/excel`.

## Rumus (dari workbook)
- **Skor Worth** = `ROUND(Nilai × Relevansi × FaktorBiaya ÷ Jam^HourExponent + ExpiryRiskWeight × Nilai × Risiko ÷ 5, 2)`
- **Skor LinkedIn** = `ROUND((Nilai + Demand) × Verifikasi, 1)`
- **Rekomendasi**: rank di antara item gratis menurut Worth: ≤10 Ambil sekarang, ≤22 Lanjut, ≤32 Opsional, sisanya Nanti. Item berbayar masuk "Berbayar – lihat nanti".
- **Skor Profil** = `Base + ROUND(MaxCred × (1 − e^(−ΣLinkedIn ÷ K)), 1) + AreaTercakup × PoinPerArea`, maksimal 100. Sebuah area dihitung tercakup kalau ada item dengan skor LinkedIn ≥ MinAreaScore di area itu.
  - *Target bulan N* = item rencana s/d bulan N yang tidak di-skip.
  - *Skor sekarang* = sertifikasi berstatus Done.
- `IsOracleFree = false`: item Oracle gratis dianggap Skipped di roadmap dan skor.
