# Salt okunur güncellemeler, görevler ve bilgisayar GPO’ları

Üç panel de ayrı yetkiye sahip, güvenilir bir hedefte aynı envanter kanalıyla çalışır. IP ile girişte doğrulanabilir FQDN gerekir. Uygulama hedefe ayar yazmaz.

| Panel | Okunan veri ve doğru yorum | Hedefte gereken |
|---|---|---|
| Kurulu güncellemeler | `Win32_QuickFixEngineering`: KB kimliği ve Windows’un döndürdüğü ham tarih. Boş tarih mümkündür. CBS kapsamıdır; tüm Windows Update geçmişini, MSI paketlerini veya uyumluluğu kanıtlamaz. | WinRM TCP 5986 veya 5985, Kerberos ve `root/cimv2` okuma. |
| Zamanlanmış görevler | `Get-ScheduledTask`: görevin adı, yolu ve durumu. Eylemler, argümanlar ve kimlik bilgileri gösterilmez. | WinRM TCP 5986 veya 5985, Task Scheduler hizmeti ve hesabın görevleri okuma izni. |
| Bilgisayar GPO’ları | `RSOP_GPO`: etkin, erişimi engellenmemiş ve WMI filtresinden geçen bilgisayar kayıtları. Kullanıcı ilkesi, politika yenilemesi veya tüm linklerin etkinliğinin kanıtı değildir. | WinRM TCP 5986 veya 5985, Kerberos ve `root/RSOP/Computer` okuma. |

Her sayfa en fazla 100 satır gösterir; 101. satır tespit edilirse sınır uyarısı görünür.
Boş liste, erişim reddi ve sağlayıcı hatası aynı sonuç değildir. WinRM dinleyicisini,
sertifika zincirini, kapsamı dar firewall kurallarını ve yetkileri kurum yönetir.
BerAdmin bu önkoşulları değiştirmez ve PowerShell politikasını atlamaz.

- [Microsoft QFE](https://learn.microsoft.com/en-us/windows/win32/cimwin32prov/win32-quickfixengineering)
- [Microsoft Task Scheduler](https://learn.microsoft.com/en-us/powershell/module/scheduledtasks/get-scheduledtask)
- [Microsoft RSoP](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/policy/rsop-gpo)
