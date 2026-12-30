# PC Doctor Kullanım Kılavuzu

## Kurulum

1. `PC-Doctor-Setup.exe` dosyasını aç, sihirbazı izle.
2. Program imzasız olduğu için Windows SmartScreen uyarabilir. Dosyayı geliştiriciden aldıysan **Ek bilgi → Yine de çalıştır**'ı seç.
3. Kaldırmak için: **Ayarlar → Uygulamalar → PC Doctor**.

## İlk adım

**Genel Bakış → Sistemi tara.** 14 denetim çalışır, hiçbir şey değişmez. Sonuçlar *Normal, Bilgi, Uyarı, Kritik* diye ayrılır.

## Sayfalar

| Sayfa | Ne zaman kullanılır |
|---|---|
| Donanım İzleme | Kullanım ve sıcaklıkları canlı izlemek, CSV kaydetmek |
| PC Sağlığı | Puanın neden düştüğünü görmek |
| Sistem Tanılama | Çökme ve hataların nedenini aramak, SFC/DISM çalıştırmak |
| Temizlik | Yer açmak; büyük, eski ve kopya dosyaları bulmak |
| Performans | Açılışı hafifletmek, güç planını seçmek, değişiklikleri geri almak |
| Sürücüler | Sorunlu aygıtı bulmak, sürücüleri yedeklemek |
| Diskler | SSD ömrünü ve sıcaklığını görmek |
| Güvenlik Merkezi | Defender'ı denetlemek, şüpheli dosyayı incelemek |
| Oyun Performansı | FPS ve takılmaları ölçmek |
| Ağ Araçları | Bağlantı sorununun yerini bulmak, hız ölçmek |
| Raporlar | PDF, HTML ya da TXT rapor almak |

## Sık sorulanlar

**İşlemci sıcaklığı neden “Desteklenmiyor”?** İşlemcinin iç sensörü yönetici izni ve imzalı PawnIO sürücüsü ister. İstersen <https://pawnio.eu> adresinden kur, sonra PC Doctor'u yönetici olarak aç.

**FPS nasıl ölçülür?** PC Doctor'u yönetici olarak aç, oyunu başlat, **Oyunları bul → FPS ölç**'e bas, oyna, dönüp **Ölçümü bitir**'e bas.

**Kapattığım başlangıç uygulamasını nasıl açarım?** Performans → Değişiklikler → **Geri al**.

**“≈” ne demek?** Değer ölçüm değil, tahmin.

## Gizlilik

PC Doctor veri toplamaz, hesap istemez, dosya göndermez. İnterneti yalnızca şu durumlarda kullanır:

| Ne zaman | Adres |
|---|---|
| Tam tarama ve bağlantı denetimi | `msftconnecttest.com`, `www.microsoft.com` (DNS) |
| Ping ve DNS testi | Senin yazdığın adres |
| Genel IP (iznini ister) | `api.ipify.org` |
| Hız testi (iznini ister) | `speed.cloudflare.com` |
| Sürücü güncellemesi sorgusu | Windows Update |

Bütün kayıtlar `%LOCALAPPDATA%\PC Doctor` klasöründedir; Ayarlar'dan görüp silebilirsin.
