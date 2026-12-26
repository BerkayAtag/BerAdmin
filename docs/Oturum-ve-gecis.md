# Windows oturum açma kayıtları ve istemci geçişleri

## Oturumlar

Yetkili hedefi seçin, onay kutusunu işaretleyin ve Oturumlar sekmesinde **Seçili listeyi oku** düğmesine basın. Kaynak, root/cimv2 altındaki Win32_LogonSession ve Win32_LoggedOnUser ile ilişkili Win32_Account kayıtlarıdır. Etkileşimli (2), uzak etkileşimli (10), önbellekli etkileşimli (11) ve önbellekli uzak etkileşimli (12) türleri okunur. Hesap, oturum açma kimliği ve sayısal tür ayrı sütunlardadır. Kimlik, WMI logon kimliğidir; RDP bağlantı durumu veya masaüstü oturum numarası bu sorgudan çıkarılamaz. Hesap ilişkisi dönmeyen kayıtta — gösterilir. Sıfır sonuç, yetki reddi ve sağlayıcı hatası ayrı gösterilir.

WinRM (TCP 5986 veya 5985), Kerberos, doğrulanmış FQDN, HTTPS’te geçerli sertifika, Winmgmt ve ilgili sınıf/ilişki okuma izinleri gerekir. Liste en çok 100 satırdır. 25 saniyelik süre bütçesi ad doğrulaması ve sorguyu kapsar. Hedef, sekme ve onay değişimi eski isteği geçersiz kılar.

## Explorer ve Uzak Masaüstü

Üç düğmeden yalnız açmak istediğiniz istemciyi seçin. Kısa ad, tam ad veya özel IP yazabilirsiniz; adı DNS’te bulunmayan bir IP adresi olduğu gibi kullanılır. BerAdmin hedefi doğrulayıp ad, özel IP ve eylemi gösterir. Onay verilirse DNS eşleştirmesini yeniden denetler. Hedef değişmişse istemci açılmaz. İşletim sisteminin kurulu explorer.exe veya mstsc.exe dosyasına tek bir argüman verilir. Windows'un kendi istemci kimlik doğrulama politikaları ve kullanıcı etkileşimi geçerlidir.

| Geçiş | Hedef koşulları |
|---|---|
| Explorer C$ / D$ | SMB TCP 445, LanmanServer, uygun firewall kapsamı, yönetim paylaşımının varlığı, paylaşım/NTFS yetkileri ve kurumun UAC politikası. D: birimi veya D$ paylaşımı bulunmayabilir. |
| Uzak Masaüstü | Varsayılan RDP TCP 3389, Remote Desktop Services (TermService), RDP firewall kuralı, NLA ve uzak etkileşimli oturum açma hakkı. İstemci varsayılan portu kullanır. |

İstemcinin başlatılması, hedefin paylaşımı açtığını veya RDP oturumunun kurulduğunu doğrulamaz. BerAdmin parola sağlamaz ve istemcideki oturumu izlemez. İstemci teslimden sonra adı yeniden çözebilir. Kullanıcı onayında görülen IP ile son uzak soketin aynı olup olmadığı Windows labında ve kurumun ağ sınırlarında doğrulanmalıdır.

## PowerShell ve CMD

**PowerShell** ve **CMD** düğmeleri, hedefe Microsoft'un PsExec aracıyla bağlı ayrı bir pencere açar. Hedef, diğer geçişlerdeki gibi doğrulanır ve onayınız alınır. Yazdığınız komutlar hedefte, geçerli Windows kimliğinizin yetkisiyle çalışır. BerAdmin bunları görmez ve oturum kaydına yazmaz; kayda yalnız pencerenin açıldığı eklenir.

PsExec BerAdmin paketinde yer almaz; ilk kullanımda onayınızla Microsoft'tan iner ve `%LOCALAPPDATA%\BerAdmin` klasöründe durur. İndirme çalışmazsa aynı pencere, dosyayı koyacağınız klasörün tam yolunu gösterir:

![PsExec'in ilk kullanım penceresi: lisans bağlantısı, klasör yolu ve indirme adresi](images/psexec.png)

- Hedefte TCP 445 ve `ADMIN$` paylaşımı açık, hesabınız yerel yönetici olmalıdır. WinRM, PowerShell uzaktan yönetimi veya önceden kurulmuş bir program gerekmez. Kısa ad, tam ad ve IP ile çalışır.
- Etki alanı dışında yerel bir hesapla bağlanıyorsanız Windows, uzaktan gelen yerel yöneticilerin yetkisini [UAC uzak kısıtlamalarıyla](https://learn.microsoft.com/troubleshoot/windows-server/windows-security/user-account-control-and-remote-restriction) düşürür ve "Access is denied" görürsünüz.
- İstemde hedefin adı görünür: `[PC-0142] PS C:\>` ve `[PC-0142] C:\>`.
- Oturumu `exit` yazarak bitirin. PsExec hedefteki geçici `PSEXESVC` hizmetini oturum sonunda kaldırır. Pencereyi çarpıyla kapatırsanız hedefteki komut satırı yine kapanır, ama hizmet PsExec o hedefte bir daha kullanılana kadar kalır.
- Oturum kurulamazsa veya kapanırsa pencere bunu yazar ve Enter ile kapanır. Yerel bir komut satırına dönmez; böylece hedef için yazdığınız komut kendi bilgisayarınızda çalışmaz.
- Aynı bilgisayara birkaç saniye içinde iki farklı adla (örneğin önce adı, sonra IP'siyle) bağlanırsanız PsExec ilk denemede "The data is invalid" der. BerAdmin 15 saniye sonra kendiliğinden bir kez daha dener.
- Pencereden hedefin eriştiği ağ paylaşımlarına ulaşamazsınız: PsExec kimliğinizi ikinci bir bilgisayara taşımaz.
- Ctrl+C çalışan komutu değil oturumu bitirir. Ekranı kendisi yöneten programlar için Uzak Masaüstü'nü kullanın.
- Defender'ın [PsExec ve WMI kaynaklı işlemleri engelleyen kuralı](https://learn.microsoft.com/defender-endpoint/attack-surface-reduction-rules-reference#block-process-creations-originating-from-psexec-and-wmi-commands) açıksa oturum açılmaz. BerAdmin bunu aşmaz.

Hedefin 445 kapısına ulaşılamıyorsa pencere WinRM'i dener (`Enter-PSSession`, `winrs`; önce 5986, orada dinleyen yoksa 5985). Bu yolda hedefi adıyla yazın; etki alanı dışında Windows, hedefin sizin tarafınızdan `TrustedHosts` listesine eklenmesini ister.

## Kurulu uygulamalar

**Kurulu uygulamalar** düğmesi, hedefin kayıt defterindeki kaldırma kayıtlarını (HKLM 64 bit, HKLM 32 bit ve oturumu açık kullanıcıların HKCU kayıtları) PsExec üzerinden okur. Ad, sürüm, yayımcı, kurulum tarihi, boyut, kapsam ve kaldırma komutu sütunları sıralanabilir; arama kutusu listeyi daraltır, **Listeyi kopyala** Excel'e yapıştırılabilecek bir tablo verir.

- Yalnız listeler. Kaldırma komutunu gösterir, çalıştırmaz.
- Windows'un kendi listesinde göstermediği sistem bileşenleri ve güncellemeler ayrı bir kutuyla açılır.
- Kurulum tarihi ve boyut, programın kendi yazdığı bilgidir; bazı programlar bunları boş bırakır.
- Microsoft Store uygulamaları ve o anda oturumu açık olmayan kullanıcıların kendine kurdukları listede yer almaz.
- Yanıt, hedefin `Windows\Temp` klasöründe geçici bir dosyayla gelir ve okununca silinir.
- 445 kapalıysa envanterin WinRM listesi kullanılır; o liste en çok 100 satırdır ve tarih ile boyut içermez.

## Açık Windows kabulü

Tek yetkili lab hedefinde sınırlı kullanıcıyla boş liste/erişim reddi, yerel ve RDP logon türleri, hesap ilişkisi bulunmaması, D$ yokluğu, RDP NLA reddi, istemcinin eksik olması, değişen DNS ve varsayılan Hayır onayı sınanmalı. TR/EN, iki tema, DPI ve pencere kapatılırken iptal denenmeli. Otomatik testler gerçek DNS, CIM, Explorer veya mstsc çağırmaz.
