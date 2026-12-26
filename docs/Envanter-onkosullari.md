# Windows envanteri: önkoşullar

Genel bakış bölümü yalnızca hedefin Windows adı/sürümü, UTC son açılışı, işlemci adları, fiziksel RAM ve sabit mantıksal disklerin kapasite/boş alanını okur. Dört sabit CIM sınıfı kullanılır: Win32_OperatingSystem, Win32_Processor, Win32_ComputerSystem ve DriveType=3 ile Win32_LogicalDisk. Disk harfi atanmamış tüm bağlama noktalarının listesi kapsam dışıdır.

## Kurumun mevcut önkoşulları

- Kaynak Windows 11 x64, Windows PowerShell 5.1 ve CimCmdlets. .NET uygulamayla birlikte gelir. Sabit betik yerel süreçte çalışır. Windows istemcileri yürütme ilkesi ayarlanmamış olarak gelir ve bu durumda tüm betik dosyalarını engeller. BerAdmin yalnız hiç ilke seçilmemişse kendi betiğini `RemoteSigned` ile başlatır; bilgisayarda, kullanıcıda veya Grup İlkesi’nde seçilmiş bir ilkeyi değiştirmez ve aşmaz. Kurum yürütme ilkesi, WDAC/AppLocker, kısıtlı dil ve betik imzası gereksinimleri geçerlidir. Kaynak paketteki betik imzasızdır. İmza gerekiyorsa kurum betiği önce imzalayıp onaylı baytları uygulamaya gömerek derlemelidir. Uygulama çalıştırılan dosya için gömülü kopyayla hash eşitliği arar. Politika engelinde durulur.
- Hedefte WinRM servisi ve TCP 5986 (HTTPS) veya TCP 5985 (varsayılan dinleyici), Windows Management Instrumentation (Winmgmt), WMI WSMan eklentisi ve ilgili root/cimv2 sağlayıcıları. Önce 5986 denenir. 5985 yalnız 5986’da dinleyen yoksa kullanılır; 5986’daki sertifika hatası 5985’e geçirmez. İki yolda da Kerberos zorunludur ve [WinRM iletileri Kerberos ile şifrelenir](https://learn.microsoft.com/powershell/scripting/security/remoting/winrm-security). WinRM, Windows Server’da açık, Windows 11’de kapalı gelir; kurum bunu Grup İlkesi ile veya `Enable-PSRemoting` ile açar. Inbound firewall kapsamı yalnızca onaylı yönetim kaynağını içermeli. Kaynaktan hedefe DCOM dinamik portları veya TCP 445 bu işlem için gerekli değildir.
- FQDN tek bir RFC 1918 veya IPv6 ULA adresine çözülmelidir. Özel IP girişinde Windows DNS istemcisinden PTR kayıtları okunur. Tek bir farklı geçerli FQDN kabul edilir. Mutlak ileri adın A/AAAA cevabı yalnız girilen IP olmalıdır. Ad kısa, belirsiz, kapsam dışı ya da eşleşmiyorsa işlem durur.
- Sağlayıcı CIM oturumundan hemen önce mutlak adı yeniden denetler, ardından FQDN ve açık Kerberos seçimiyle bağlanır. HTTPS’te standart sertifika doğrulaması da yapılır. İstemcinin geçerli Windows oturumunda uygun Kerberos bileti edinebilmesi, hedef SPN eşleşmesi, doğru saat, erişilebilir KDC ve HTTPS’te FQDN ile eşleşen güvenilir sunucu sertifikası gerekir. Bu yüzden etki alanı üyesi olmayan bir hedefte envanter okunamaz. Bu koşulları uygulama oluşturmaz. Parola girişi ve NTLM geri dönüşü yoktur.
- Yerleşik CIM istemcisi adı bağlantı sırasında kendisi de çözebilir. Ön denetim ile bağlantı arasında DNS değişirse uzak soketin aynı IP olduğu uygulama tarafından garanti edilemez. Mutlak özel IP sınırı gereken ağda mevcut çıkış kuralları ve gerçek bağlantı adresi lab kabulünde doğrulanmalıdır.
- WinRM hizmet ACL ve WMI namespace üzerindeki uzak okuma hakları (Enable Account, Remote Enable) gerekir. GPO, mevcut dinleyici ve kimlik politikalarını denetler. Uygulama güvenlik kuralı, TrustedHosts, kimlik bilgisi, yürütme ilkesi veya sertifika doğrulaması değiştirmez.
- PowerShell çalıştırma izni olmayan kurumlarda bu sürümün envanter eylemi kullanılamaz. Ayrı kurum onayından sonra sabit sorgulu yerleşik MI API sağlayıcısı değerlendirilebilir.

## Kullanım ve kabul

Tercihen kurum FQDN’ini girin, bu hedef için yetki kutusunu işaretleyin, “Windows envanterini oku”yu seçin. Kısa adla envanter yerine kurumun tam DNS adı istenir. TCP 445 denetimi bağımsızdır. Toplam süre bütçesi 25 saniye, CIM işlem zaman sınırı 10 saniyedir. Sonuçlar yalnız bellekte gösterilir. Adresi değiştirme, onayı kaldırma ve pencereyi kapatma yerel okumayı iptal eder. Eski hedefin geç gelen sonucu gösterilmez.

Windows labında oturum kimliği ve sertifika doğrulaması, güvenilmeyen sertifika, kapalı dinleyici, erişim reddi, eksik WMI sınıfı, kısıtlı PowerShell, iptal, zaman aşımı ve hedef değişimi denenmelidir. Sonuçlar hedefteki yerel sistem bilgileriyle karşılaştırılmalıdır. Disk alanı GiB olarak gösterilir. TR/EN, iki tema ve DPI kabulü açık. Kesin olarak sınıflandırılamayan CIM hatasında olası önkoşullar gösterilir; tek bir neden teşhis edilmez.


## AD ve forest kabulü

Tek domain için gerçek FQDN, HTTPS kullanılıyorsa sertifika zinciri/adı, Kerberos servis bileti ve yalnız okuma izni birlikte doğrulanmalı. Farklı forest için ayrıca DNS yönlendirmesi, güven yönü, seçici kimlik doğrulama, SPN sahipliği ve hedef yetkileri ayrı sınanmalı. Forest geçişi denenmedi. PTR sorgusu sırasında kullanıcı iptali sonucu derhal geçersiz kılar; başlamış yerel Windows DNS çağrısı sistem zaman aşımına kadar sürebilir.

Başvuru: [Microsoft WinRM HTTPS](https://learn.microsoft.com/en-us/troubleshoot/windows-client/system-management-components/configure-winrm-for-https) ve [WinRM kimlik doğrulama seçenekleri](https://learn.microsoft.com/en-us/windows/desktop/WinRM/authentication-constants).
