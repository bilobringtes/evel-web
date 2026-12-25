# Eigene Zertifizierungsstelle für den Angriffsserver, nur für diesen Prüf-PC: zertifikat.sh Ordner
set -e
export MSYS_NO_PATHCONV=1
mkdir -p "$1"; cd "$1"
openssl req -x509 -newkey rsa:2048 -nodes -days 5 -keyout ca.key -out ca.pem -subj "/CN=EVEL Web Pruefung" -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign,cRLSign" 2>/dev/null
openssl req -newkey rsa:2048 -nodes -keyout k.pem -out c.csr -subj "/CN=gut.angriff.test" 2>/dev/null
printf 'subjectAltName=DNS:gut.angriff.test,DNS:*.angriff.test\nextendedKeyUsage=serverAuth\nbasicConstraints=CA:FALSE\n' > e.txt
openssl x509 -req -in c.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 5 -extfile e.txt -out c.pem 2>/dev/null
certutil.exe -f -addstore Root ca.pem | tail -1
