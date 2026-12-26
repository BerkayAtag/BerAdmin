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

## Açık Windows kabulü

Tek yetkili lab hedefinde sınırlı kullanıcıyla boş liste/erişim reddi, yerel ve RDP logon türleri, hesap ilişkisi bulunmaması, D$ yokluğu, RDP NLA reddi, istemcinin eksik olması, değişen DNS ve varsayılan Hayır onayı sınanmalı. TR/EN, iki tema, DPI ve pencere kapatılırken iptal denenmeli. Otomatik testler gerçek DNS, CIM, Explorer veya mstsc çağırmaz.
