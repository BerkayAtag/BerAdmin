# Salt okunur teşhisler

Tek hedefi doğrulayıp yetki kutusunu işaretleyin. İlgili sekmede **Seçili listeyi oku** düğmesine basın. Her okuma kendi sonucunu gösterir. Sonuç, yetki hatası, eksik sağlayıcı ve süre dolumu ayrı değerlendirilir. Hedef veya sekme değiştiğinde sonuç temizlenir. Her sorgu için toplam zaman bütçesi 25 saniyedir.

| Sekme | Okunan veri | Yorum |
|---|---|---|
| Sistem / Uygulama olayları | Win32_NTEventlogFile ile seçili kanalın görünürlüğü; Win32_NTLogEvent üzerinden son 24 saatteki hata/uyarıların UTC zamanı, kaynağı, olay kimliği ve türü | Her seçimde en fazla 100 kayıt gösterilir. Sınırda sağlayıcıdan bir ek kayıt okunarak kesilme belirtilir. Son 100 kaydın zaman sırasına göre seçildiği varsayılmaz. |
| ConfigMgr | Yalnız CcmExec hizmetinin durumu ve başlangıç türü | Hizmet kaydı bulunmazsa eksik hizmet gösterilir. |
| BigFix | Yalnız BESClient hizmetinin durumu ve başlangıç türü | Running, gözlem anındaki hizmet durumudur. Site, relay, bağlantı veya politika alımını kanıtlamaz. |
| BitLocker | Win32_EncryptableVolume ile sürücü harfi, ProtectionStatus, ConversionStatus; GetLockStatus ile kilit kodu | Harfsiz birimler — ile gösterilir. Eksik veya okunamayan durum bir değerle doldurulmaz. |

Olay mesajı, ekleme dizeleri, ikili veri ve Security kanalı istenmez. Ham olay içeriği kaynak Windows makinesinde kalır. BerAdmin olay sonuçlarını dosyaya, denetim günlüğüne veya harici bir servise yazmaz. Kurumsal Windows denetim politikalarına müdahale etmez. BitLocker kurtarma verileri ve anahtar koruyucuları sorgulanmaz.

## Bağlantı ve yetki

Bütün sorgular mevcut FQDN/Kerberos ve WinRM (5986 veya 5985) yolunu kullanır. Hedefte WinRM dinleyicisi, HTTPS’te geçerli sertifika, ilgili firewall izni, WinRM, Winmgmt ve kurumca izinli sabit CIM okumaları gerekir. Olaylar için Windows Event Log, root/cimv2 sınıfları ve ilgili günlüklerin okuma ACL'leri gerekir. Hizmetler root/cimv2 içinden okunur; yönetim sunucusuna bağlantı kurulmaz. BitLocker için root/cimv2/Security/MicrosoftVolumeEncryption sağlayıcısı ve durum yöntemini çağırma yetkisi gerekir. Microsoft, bu yöntemler için yönetici yetkisi ve şifreli bağlantı belirtir. Uygulama yetki yükseltmez. [Microsoft sınıf belgesi](https://learn.microsoft.com/en-us/windows/win32/secprov/win32-encryptablevolume)

## Windows kabulü

Tek yetkili lab hedefinde iki günlük için boş ve 100 üzeri sonuç, günlük görünürlüğü/ACL, iki hizmetin ayrı ayrı yok/durmuş/çalışır durumları, BitLocker sağlayıcısının yokluğu, harfsiz ve kilitli birim, iptal, sekme değişimi, dil, DPI ve iki tema doğrulanmalıdır. Saat filtresi istemci UTC saatini kullanır. Mevcut Oturumlar sekmesi etkileşimli logon kayıtlarını gösterir; etkin RDP bağlantısının kanıtı değildir. CIM istemcisinin yeniden DNS çözümüne ilişkin önceki kabul koşulu sürer.
