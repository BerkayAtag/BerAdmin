# Servisler, işlemler ve kurulu Win32 uygulamaları

Hedefi girip yetki kutusunu işaretleyin. Sekmeyi açın ve **Seçili listeyi oku** düğmesine basın. Sekme açılışı ağ sorgusu başlatmaz. Sekme veya hedef değişimi ve onayın geri alınması yerel okumayı iptal eder, eski tabloyu temizler. Yetki hatası ilgili sekmede gösterilir.

| Sekme | Sabit kaynak | Alanlar |
|---|---|---|
| Servisler | root/cimv2, Win32_Service | Ad, durum, başlangıç türü |
| İşlemler | root/cimv2, Win32_Process | Ad, anlık PID |
| Kurulu Win32 uygulamaları | root/default StdRegProv, HKLM Uninstall ve WOW6432Node Uninstall | DisplayName, varsa DisplayVersion, kayıt görünümü |

Üç sekme de önceki sürümün doğrulanmış FQDN, Kerberos ve WinRM (5986 veya 5985) yolunu kullanır. WMI namespace ve sınıf okuma haklarına ek olarak uygulama sekmesi için ilgili anahtarlarda okuma ve StdRegProv EnumKey/GetStringValue yöntemlerini çağırma izni gerekir. Uygulama, Windows hizmetlerinde, süreçlerde veya kayıt defterinde değişiklik yapmaz. Ayrıntılar [envanter önkoşullarında](Envanter-onkosullari.md).

Her liste en çok 100 satır gösterir. Servis ve işlem okumalarında süre bütçesi 25 saniye, uygulamalarda 120 saniyedir. Uygulama okuması en çok 400 alt anahtardaki değerleri inceleyebilir. Köklerin adları sağlayıcıdan topluca gelir. Gösterim veya inceleme sınırına ulaşıldığında kısmi sonuç belirtilir. Süre dolumu ve izin reddi boş liste olarak gösterilmez.

1.1.0'dan beri uygulama listesi önce [PsExec yoluyla](Oturum-ve-gecis.md#kurulu-uygulamalar) okunur. Bu sayfadaki sınırlar, hedefin 445 kapısına ulaşılamadığında kullanılan WinRM listesi içindir.

Uygulama listesi yerel HKLM görünümü ile WOW6432Node görünümünden sırayla kayıt alır. Native etiketi hedefin yerel kayıt görünümünü belirtir. İki görünümdeki aynı adlı kayıtlar ayrı tutulur. Kayıtlı adı bulunmayan anahtarlar, HKCU ve Uninstall kaydı bırakmamış yazılımlar kapsam dışıdır. Win32_Product ve MSI bakım sorgusu kullanılmaz. Kullanıcı oturumları sonraki fazdadır.

## Windows kabulü

Tek onaylı lab hedefinde, yetkili ve kısıtlı hesaplarla üç kaynak bağımsız sınanmalıdır. 64 bit hedefte iki kayıt görünümü, 32 bit hedefte eksik WOW ağacı, eksik sürüm, boş liste, 100'ü aşan kayıt ve 400 anahtar sınırı kontrol edilmelidir. Uygulama okumasının süresi ölçülmelidir. İptal sırasında hedef ve sekme değişimi, TR/EN, iki tema ve %100/%150 DPI kontrolü bekliyor. CIM istemcisi adı son kontrolden sonra yeniden çözebilir; bağlantının gerçek adresi ve ağın çıkış sınırları lab kabulüne dahildir.
