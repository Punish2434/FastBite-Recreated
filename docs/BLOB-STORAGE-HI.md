# FastBite · Azure Blob Storage

## तस्वीर browser तक कैसे पहुँचती है

Storage account में container एक नाम वाली जगह है। उस container में हर file को blob कहते हैं। FastBite की दोनों kitchens और तीन dishes अभी एक ही 823-byte SVG दिखाती हैं। इसलिए इस उदाहरण में catalogue container में food.svg की एक copy काफी है।

Browser → FastBite /images/food.svg → process cache → managed identity → private catalogue/food.svg

Image का public URL वही है। Storage account की key या SAS browser को नहीं मिलती। SQL में ImageUrl बदले बिना यह काम करता है। Owner की नई /uploads files इस उदाहरण से अलग हैं।

## Code पढ़ने का क्रम

1. FastBite/Program.cs में UseCatalogueBlob को UseStaticFiles से पहले पढ़ें। इससे default image request पहले Blob reader तक जाती है।
2. FastBite/Services/CatalogueBlob.cs में Catalogue__StorageAccount का मान केवल account name होता है। Setting न होने पर app अपनी original image दिखाती है।
3. ManagedIdentityCredential app की system identity लेता है। उसे केवल catalogue container पर Storage Blob Data Reader चाहिए। कोई anonymous access नहीं चाहिए।
4. पहली read पर code 4 सेकंड तक प्रयास करता है। SVG में executable content हो सकता है, इसलिए original bytes से मेल मिलने पर ही इसे serve करता है। Artwork बदलने के लिए packaged copy भी साथ बदलें।
5. एक process में सफल read 24 घंटे के लिए cache होती है। Browser cache एक घंटे की है। Failed read के बाद एक घंटे तक local fallback चलता है। App restart पर memory cache खाली हो जाती है।
6. 20 अक्टूबर 2027 UTC से code फिर packaged image दिखाता है। इससे केवल इस reader की requests रुकती हैं। बिल रोकने के लिए storage में बची files और अन्य usage अलग से जाँचें।

## Offline test

Project root में नीचे की command चलाने पर fake Blob client और local HTTP server से तीन cases जाँचते हैं। Azure sign-in या storage खर्च की जरूरत नहीं है।

```bash
dotnet run --project tests/BlobOffline
```

Expiry के बाद दस requests पर कोई Blob read नहीं होना चाहिए। अन्य cases में दस concurrent requests के लिए एक download होना चाहिए। Success, access denied और content mismatch तीनों में सही bytes मिलने चाहिए।

## Live verification

Live deployment के बाद यह command response headers दिखाती है।

```bash
curl -sSI https://fastbite-fde-2027.azurewebsites.net/images/food.svg
```

X-FastBite-Image में azure-blob का मतलब verified Blob data और packaged का मतलब local fallback है। Header न हो तो configuration, cutoff और deployed build जाँचें। 403 आने पर role का scope और identity देखें। 404 पर container और case-sensitive blob name जाँचें।

## Cost

30 दिसंबर 2026 को Portal ने free services की expiry 20 दिसंबर 2027 दिखाई। Monthly shared meters में 5 GB Hot LRS, 20,000 reads, 10,000 writes और 20,000 list/create operations हैं। Pay-As-You-Go में hard cap नहीं है। Azure Portal → Subscriptions → Overview → View all free services में usage और Cost Analysis में Storage service जाँचें।
