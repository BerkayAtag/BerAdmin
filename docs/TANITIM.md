<div align="center">

# Destek için gereken her şey tek pencerede

**BerAdmin**, Windows yöneticilerine hazır komutlar, yerleşik yönetim araçları ve uzak bilgisayar desteğini bir arada sunar.<br>
Hedef bilgisayara ajan kurulmaz.

`Windows 11` · `Ajansız` · `Türkçe / English` · `Açık ve koyu tema`

[**Özellikler**](#neler-hazır-geliyor) · [**Ekranlar**](#ekranlar) · [**Güvenlik**](#yönetim-ilkeleriniz-değişmez) · [**Çalıştırma**](#çalıştırma)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/genel-bakis-koyu.png">
  <img src="images/genel-bakis.png" alt="BerAdmin genel bakış ekranı: bilgisayar bilgisi, uyarılar, diskler ve sık sorun kısayolları" width="900">
</picture>

</div>

## Neler hazır geliyor

Komutları aramanız ya da ezberlemeniz gerekmez.

| | |
|---|---|
| **37 hazır komut** | Ağ, sistem, kimlik ve GPO, onarım, güvenlik, SCCM / Intune. Çıktı uygulamada görünür, tek tıkla kopyalanır. |
| **6 hazır çözüm akışı** | Ağ yok, bilgisayar yavaş, yazıcı kuyruğu, grup ilkesi, bozuk Windows dosyaları, yönetim istemcisi. |
| **18 Windows aracı** | Olay Görüntüleyicisi, Aygıt ve Disk Yönetimi, Hizmetler, Kayıt Defteri ve diğerleri. |
| **Uzak bilgisayar** | Bilgisayar Yönetimi, Servisler, Olay Görüntüleyicisi, C$ / D$, Uzak Masaüstü, Uzaktan Yardım ve ping, rota, DNS, port testleri. |
| **Salt okunur envanter** | 13 bölüm: donanım, servisler, süreçler, uygulamalar, oturumlar, olaylar, BitLocker, güncellemeler, görevler, GPO. |
| **Genel bakış ve rapor** | Disk, bellek ve bekleyen yeniden başlatma uyarıları. Oturumda yaptıklarınız destek kaydına eklenecek rapora dönüşür. |

## Sık karşılaşılan sorunlar

Bir sorun seçin, adımlar sırayla gelsin.

`Ağa erişemiyor` `Bilgisayar yavaş` `Yazıcı kuyruğu takıldı` `Grup ilkesi uygulanmıyor` `Windows dosyaları bozuk` `SCCM / Intune istemcisi`

## Ekranlar

Görüntüler uygulamanın kendisinden, GitHub'ın Windows test makinesinde alındı.

| Hazır komutlar | Uzak bilgisayar |
|:---:|:---:|
| ![Hazır komutlar ve komut çıktısı](images/hazir-komutlar.png) | ![Uzak bilgisayar ekranı: hedef, konsollar ve hızlı testler](images/uzak-bilgisayar.png) |
| **Windows araçları** | **Koyu tema** |
| ![Windows araçları ekranı](images/windows-araclari.png) | ![Koyu temada hazır komutlar](images/hazir-komutlar-koyu.png) |

## Yönetim ilkeleriniz değişmez

- **Serbest komut yok:** Yalnız uygulamayla gelen sabit komutlar çalışır. İçlerine sadece doğrulanmış hedef adı ya da adresi yazılır.
- **Önce onay:** Ayar değiştiren ya da yönetici isteyen komutlar sorar. Yönetici yetkisi Windows'un UAC penceresinden alınır.
- **Parola saklanmaz:** Mevcut Windows kimliğiniz kullanılır. Güvenlik duvarı kuralı açılmaz; uzak işlemler özel ağ adresleriyle sınırlıdır.

## Çalıştırma

1. **Actions** sekmesinde son başarılı `Windows CI` çalışmasından `BerAdmin-0.2.0-win-x64-unsigned` paketini indirin.
2. Tüm dosyaları aynı klasöre açın ve `BerAdmin.Desktop.exe` dosyasını çalıştırın. .NET kurulumu gerekmez.
3. Paket **imzasızdır**. Uygulama Denetimi (App Control) açık bilgisayarlar onu engeller; izinli bir test bilgisayarında deneyin.

---

<div align="center">

BerAdmin 0.2.0 ön sürüm · Berkay Atağ · [Proje sayfasına dön](../README.md)

</div>
