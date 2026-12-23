# Üçüncü taraf bildirimleri

## PhoneBox — touchpad, Discord ve AI kotaları

Telefondaki **Touchpad** widget'ının hareketleri (hız eğrisi, dokunma/basılı tutma süreleri, iki parmakla kaydırma ve
kaymaya devam etme) ile PC'deki karşılığı PhoneBox'tan uyarlanmıştır; imlecin birden çok ekranda ilerlemesi CommandCenter'a özgüdür.
İlgili dosyalar: `android/.../ui/widgets/TouchpadEngine.kt`, `src/CommandCenter.Agent.Host/Desktop/Pointer.cs`.

PC'nin yerel Discord bağlantısı ve AI kotalarını okuma biçimi de PhoneBox'tan uyarlanmıştır:
`src/CommandCenter.Agent.Host/Services/DiscordClient.cs`, `QuotaSources.cs`, `QuotaService.cs`, `CliTool.cs`.

MIT License

Copyright (c) 2026 Ersin KOÇ

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Open-Meteo — hava durumu

**Hava durumu** widget'ının verisi ve şehir araması [Open-Meteo.com](https://open-meteo.com/) hizmetinden gelir (veri: CC BY 4.0,
yer adları: GeoNames). Ücretsiz hizmet yalnızca ticari olmayan kullanım içindir; ticari kullanım ücretli plan gerektirir.
