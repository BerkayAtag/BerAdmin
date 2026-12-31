<div align="center">

# Destek için gereken her şey tek uygulamada

**BerAdmin**, bilgisayarın adını ve yetkili hesabınızı seçince o bilgisayarın araçlarını, hazır komutlarını ve komut satırını açar.<br>
Hedef bilgisayara ajan kurulmaz.

`Windows 11` · `Ajansız` · `Türkçe / English` · `Açık ve koyu tema`

### [⬇ Windows için indir](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe)

[**Özellikler**](#neler-hazır-geliyor) · [**Ekranlar**](#ekranlar) · [**Güvenlik**](#yönetim-ilkeleriniz-değişmez) · [**Kurulum**](#kurulum)

![BerAdmin'in ilk sayfası: bilgisayar adı, yetkili hesap ve Bağlan düğmesi](images/uzak-bilgisayar.png)

</div>

## Neler hazır geliyor

Komutları aramanız ya da ezberlemeniz gerekmez.

| | |
|---|---|
| **Bilgisayarı ve hesabı seçin** | Kısa ad, tam ad ya da özel IP yazın, hesabı verdiğiniz adla seçin, **Bağlan**'a basın. Windows'a yönetici hesabıyla girmeniz gerekmez. |
| **Yetkili hesaplar** | Birden fazla yönetici hesabı tanımlayın. Şifreler Windows'un veri koruma özelliğiyle şifreli saklanır. |
| **21 Windows aracı, tek pencerede** | Bilgisayar Yönetimi, Hizmetler, Olay Görüntüleyicisi, Kayıt Defteri, Yerel Kullanıcılar ve ötekiler uygulamanın içinde, uzak bilgisayara bağlı açılır; **Geri** ile dönersiniz. Bir simgeyle ayrı pencereye alıp birkaçını yan yana kullanabilirsiniz. Satıra çift tıklayınca bütün değerler kopyalanabilir bir tabloda açılır. |
| **Buradan yönetin** | Hizmet başlatın ve durdurun, görev çalıştırın, güvenlik duvarı kuralını açıp kapatın, kullanıcıya parola verin, gruba üye ekleyin, kayıt defterini düzenleyin. |
| **Dosyalar (C$, D$)** | Uzak bilgisayarın sürücüleri uygulamanın içinde açılır, şifre sorulmaz. Dosya ve klasör alın, gönderin, yeniden adlandırın, silin. |
| **İlkeler ve GPO'lar** | Bilgisayara ve oturumu açık kullanıcılara uygulanan ilkeler, değerleri ve hangi GPO'dan geldikleri; uygulanmayan GPO'ların nedeni. |
| **Kaynak İzleyicisi** | İşlemci, bellek, disk ve ağ son 5 dakikanın grafikleriyle; çekirdekler ve en yoğun işlemler canlı. |
| **62 hazır komut** | Ağ, sistem, disk, kimlik ve GPO, onarım, güvenlik, SCCM / Intune. Chkdsk ile disk onarımından güncelleme sıfırlamaya kadar; uzak bilgisayarda çalışır, çıktısı listenin yanında canlı görünür. |
| **PowerShell, CMD ve Uzak Masaüstü** | Uygulamanın içinde, hedefe bağlı. Başka sayfaya geçince açık kalır; istenince ayrı pencereye alınır. |
| **PowerShell betikleri (ISE)** | Betiği uygulamanın içinde yazın veya açın, kaydedin, F5 ile uzak bilgisayarda çalıştırın. Çıktı canlı ve renkli gelir; aynı betiği sonra başka bir bilgisayarda çalıştırabilirsiniz. |
| **Genel bakış ve rapor** | Disk, bellek ve bekleyen yeniden başlatma uyarıları, 9 sık sorun akışı. Oturumda yaptıklarınız destek kaydına eklenecek rapora dönüşür. |

## Sık karşılaşılan sorunlar

Bir sorun seçin, adımlar sırayla gelsin.

`Ağa erişemiyor` `Bilgisayar yavaş` `Yazıcı kuyruğu takıldı` `Grup ilkesi uygulanmıyor` `Windows dosyaları bozuk` `Disk sorunu` `Kendiliğinden kapanıyor` `Güncellemeler kurulmuyor` `SCCM / Intune istemcisi`

## Ekranlar

Görüntüler uygulamanın kendisinden, GitHub'ın Windows test makinesinde alındı. Bilgisayar, hesap ve liste kayıtları örnektir.

| Genel bakış | Windows araçları |
|:---:|:---:|
| ![Uzak bilgisayarın durumu, uyarılar, diskler ve sık sorun kısayolları](images/genel-bakis.png) | ![Uzak bilgisayar için Windows araçları](images/windows-araclari.png) |
| **Bilgisayar Yönetimi** | **Kayıt Defteri** |
| ![Uzak bilgisayarın Bilgisayar Yönetimi ekranı](images/bilgisayar-yonetimi.png) | ![Uzak bilgisayarın kayıt defteri](images/kayit-defteri.png) |
| **Hizmetler** | **Olay Görüntüleyicisi** |
| ![Uzak bilgisayarın hizmetleri ve düğmeleri](images/hizmetler.png) | ![Uzak bilgisayarın olay günlükleri](images/olaylar.png) |
| **PowerShell** | **Hazır komut** |
| ![Uzak bilgisayara bağlı PowerShell](images/powershell.png) | ![Uzak bilgisayarda çalışan komut ve çıktısı](images/hazir-komut.png) |
| **PowerShell ISE** | **PowerShell ISE, koyu tema** |
| ![Uzak bilgisayarda çalışan betik ve çıktısı](images/powershell-ise.png) | ![Betik ekranı koyu temada](images/powershell-ise-koyu.png) |
| **Hazır komutlar** | **Yetkili hesaplar** |
| ![Uzak bilgisayar için hazır komutlar](images/hazir-komutlar.png) | ![Yetkili hesap tanımlama ekranı](images/yetkili-hesaplar.png) |
| **Dosyalar** | **Kaynak İzleyicisi** |
| ![Uzak bilgisayarın C sürücüsü](images/dosyalar.png) | ![İşlemci, bellek, disk ve ağ grafikleri](images/kaynak-izleyicisi.png) |
| **Bilgisayar ilkeleri** | **Çift tıklayınca açılan ayrıntılar** |
| ![Uzak bilgisayara uygulanan ilkeler](images/ilkeler.png) | ![Bir aygıtın bütün değerleri, seçilip kopyalanabilir](images/ayrintilar.png) |
| **Programlar** | **Görev Yöneticisi** |
| ![Uzak bilgisayardaki programlar: ad, sürüm, yayımcı, kurulum tarihi, boyut](images/uygulama-listesi.png) | ![Uzak bilgisayardaki işlemler: bellek, işlemci süresi, hesap](images/islemler.png) |

## Yönetim ilkeleriniz değişmez

- **Hangi bilgisayarda olduğunuz hep görünür:** Sayfaların ve ayrı pencerelerin üstünde bilgisayar, adresi ve hesap yazar. Ayar değiştiren her komut önce sorar.
- **Şifre açıkta durmaz:** Şifreli dosyayı yalnız sizin Windows hesabınız, yalnız o bilgisayarda açabilir. Şifre hiçbir komut satırına yazılmaz.
- **Yalnız Microsoft imzalı PsExec:** Uzak işler Microsoft'un PsExec aracıyla yapılır. Dosyayı kendiniz ekler veya BerAdmin'e indirtirsiniz; yalnız Microsoft imzalı olan çalışır.
- **Kurumun kuralları aşılmaz:** Güvenlik duvarı kuralı açılmaz; uzak işlemler özel ağ adresleriyle sınırlıdır.

## Kurulum

1. [**BerAdmin-Setup.exe**](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-Setup.exe) dosyasını indirip çalıştırın. .NET kurmanız gerekmez.
2. Başlat menüsünden **BerAdmin**'i açın.
3. **Hesap ekle** ile yönetici hesabınızı tanımlayın, bilgisayarın adını yazın ve **Bağlan**'a basın.

Kurulum istemiyorsanız [taşınabilir paketi](https://github.com/BerkayAtag/BerAdmin/releases/latest/download/BerAdmin-portable-x64.zip) kullanın.

> [!NOTE]
> Paket henüz dijital olarak imzalı değildir. SmartScreen uyarı gösterebilir; Akıllı Uygulama Denetimi ya da kurumsal Uygulama Denetimi (App Control) açık bilgisayarlar uygulamayı engeller. Ayrıntılar ve uzak bilgisayarda gereken ayarlar [proje sayfasında](../README.md#kurulum).

---

<div align="center">

BerAdmin 1.8.1 · Berkay Atağ · [MIT lisansı](../LICENSE) · [Proje sayfasına dön](../README.md)

</div>
