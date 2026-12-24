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

## scrcpy — ekran yansıtma sunucusu

PC'deki **Ekran yansıtma** sayfası, telefonun ekranını göstermek için scrcpy'nin sunucu dosyasını değiştirmeden kullanır. Dosya kurulumla birlikte gelir
(`scrcpy/scrcpy-server`), yansıtma başlayınca telefona geçici olarak kopyalanır ve bitince silinir. İstemci tarafı (`src/CommandCenter.PhoneMirror`)
CommandCenter'a aittir; scrcpy'nin istemcisi, FFmpeg ve SDL dağıtılmaz.

- Sürüm: 5.2 — <https://github.com/Genymobile/scrcpy/releases/tag/v5.2>
- SHA-256: `24c077cb675b72adfa759e9d46a561585201a999fba172e196de85c71aae7e56`
- Lisans: Apache License 2.0. Tam metin [`src/CommandCenter.PhoneMirror/scrcpy/LICENSE.txt`](src/CommandCenter.PhoneMirror/scrcpy/LICENSE.txt),
  kurulumda `scrcpy/LICENSE.txt`.

```
Copyright (C) 2018 Genymobile
Copyright (C) 2018-2026 Romain Vimont

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

    http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
```

## NAudio — PC'de ses

Ses düzeyi, ses çıkışı seçimi ve ekran yansıtmada telefonun sesinin çalınması NAudio (`NAudio.Wasapi` 3.3.0) ile yapılır.
<https://naudio.github.io/NAudio/> — Copyright © Mark Heath 2026. MIT License: metni yukarıda, PhoneBox bölümündekiyle aynıdır.

## Open-Meteo — hava durumu

**Hava durumu** widget'ının verisi ve şehir araması [Open-Meteo.com](https://open-meteo.com/) hizmetinden gelir (veri: CC BY 4.0,
yer adları: GeoNames). Ücretsiz hizmet yalnızca ticari olmayan kullanım içindir; ticari kullanım ücretli plan gerektirir.
