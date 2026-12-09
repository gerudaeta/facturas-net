// Texto esperado portado de los snapshots del original (help.test.ts, init.test.ts, cert.test.ts), con `facturas-net` en lugar de `npx facturas`.
namespace Facturas.Net.Cli.Tests;

internal static class Snapshots
{
    public const string HelpRoot = """
facturas-net <versión>

  facturas-net <comando> [opciones]

Comandos:

  init    clave privada y CSR, más los pasos exactos en ARCA
  cert    pega el certificado que te dio ARCA y lo guarda
  check   prueba cada capa en orden y nombra la que falla
  issue   una factura de ARS 1 en homologación, solo a pedido

Opciones globales:

  --json       salida JSON (check e issue)
  --no-color   sin colores
  -h, --help   ayuda de un comando: facturas-net check --help
  -v, --version

Ejemplos:

  $ facturas-net init --cuit 20123456786 --env test
  $ facturas-net check
  $ facturas-net issue --sales-point 3 --issuer monotributo

""";

    public const string HelpInit = """
facturas-net <versión>

  clave privada y CSR, más los pasos exactos en ARCA

  facturas-net init [opciones]

Opciones:

  --cuit <cuit>             CUIT de 11 dígitos, con o sin guiones
  --env <test|production>   entorno de destino
  --name <alias>            common name del CSR (por defecto: facturas)
  --org <razón social>      organización del CSR (por defecto: el CUIT)
  --dir <directorio>        dónde escribir los archivos (por defecto: el actual)
  --force                   sobrescribe los archivos existentes
  --no-clipboard            no copia el CSR al portapapeles
  --no-paste                no pregunta por el certificado al final
  --no-color                sin colores
  -h, --help                esta ayuda

Ejemplos:

  $ facturas-net init --cuit 20123456786 --env test
  $ facturas-net init --cuit 20-12345678-6 --env production --name mi-sistema

Notas:

  Escribe arca-<entorno>.key con permisos 0600 y arca-<entorno>.csr, y
  nunca escribe en ARCA. En homologación copia el CSR al portapapeles, y
  si no puede lo imprime para copiarlo de la terminal. Al final pide el
  certificado y lo guarda como arca-<entorno>.crt; con Ctrl-C, --no-paste
  o sin terminal, lo guardás vos o lo pegás después con cert. En una
  terminal pregunta el CUIT y el entorno; sin terminal, --cuit y --env
  son obligatorios.

""";

    public const string HelpCert = """
facturas-net <versión>

  pega el certificado que te dio ARCA y lo guarda

  facturas-net cert [opciones]

Opciones:

  --env <test|production>   cuál par usar si están los dos
  --dir <directorio>        dónde están los archivos (por defecto: el actual)
  --force                   sobrescribe el certificado existente
  --no-color                sin colores
  -h, --help                esta ayuda

Ejemplos:

  $ facturas-net cert
  $ facturas-net cert --env production
  $ facturas-net cert --dir credenciales --force

Notas:

  Pegás el certificado que te dio ARCA, de -----BEGIN CERTIFICATE----- a
  -----END CERTIFICATE-----, y lo guarda como arca-<entorno>.crt junto a
  la clave que generó init. Antes verifica que sea el certificado de esa
  clave y de ese CUIT, y si no, no escribe nada. Es lo mismo que init
  pregunta al final: cert está para cuando lo dejaste para después.

""";

    public const string HelpCheck = """
facturas-net <versión>

  prueba cada capa en orden y nombra la que falla

  facturas-net check [opciones]

Opciones:

  --cert <archivo>          certificado PEM desde un archivo
  --key <archivo>           clave privada PEM desde un archivo
  --cuit <cuit>             CUIT, en lugar de ARCA_TAX_ID
  --env <test|production>   entorno, en lugar de ARCA_ENVIRONMENT
  --dir <directorio>        dónde buscar los archivos (por defecto: el actual)
  --sales-point <n>         punto de venta a verificar
  --no-cache                no reusa ni guarda el ticket WSAA
  --json                    salida JSON
  --no-color                sin colores
  -h, --help                esta ayuda

Ejemplos:

  $ facturas-net check
  $ facturas-net check --sales-point 3
  $ facturas-net check --cert arca-test.crt --key arca-test.key

Notas:

  Busca cada valor en este orden: los flags, las variables de entorno y,
  por último, arca-<entorno>.crt y arca-<entorno>.key en el directorio; de
  ahí sale también el CUIT y el entorno. Nunca escribe en ARCA: solo lee.
  Guarda el ticket WSAA en el directorio temporal del sistema para poder
  repetirse, porque ARCA rechaza un login nuevo hasta unos minutos después
  del anterior. --no-cache no lo lee ni lo escribe.

""";

    public const string HelpIssue = """
facturas-net <versión>

  una factura de ARS 1 en homologación, solo a pedido

  facturas-net issue [opciones]

Opciones:

  --sales-point <n>         punto de venta a usar
  --issuer <condición>      condición del emisor
  --cert <archivo>          certificado PEM desde un archivo
  --key <archivo>           clave privada PEM desde un archivo
  --cuit <cuit>             CUIT, en lugar de ARCA_TAX_ID
  --env <test|production>   entorno, en lugar de ARCA_ENVIRONMENT
  --dir <directorio>        dónde buscar los archivos (por defecto: el actual)
  --no-cache                no reusa ni guarda el ticket WSAA
  --json                    salida JSON
  --no-color                sin colores
  -h, --help                esta ayuda

Ejemplos:

  $ facturas-net issue --sales-point 3 --issuer monotributo
  $ facturas-net issue --sales-point 3 --issuer responsable_inscripto --json

Notas:

  Las condiciones de emisor son monotributo, responsable_inscripto,
  exento y no_alcanzado. Emite un comprobante real de homologación y se
  niega fuera de test: corre antes las capas de check, con la misma
  búsqueda de configuración, y no sigue si alguna falla. En una terminal
  pregunta el punto de venta y el emisor.

""";

    public const string InitTestClipboard = """
✓ arca-test.key          clave privada RSA 2048, permisos 0600
✓ arca-test.csr          CSR para ARCA, CN=facturas
✓ portapapeles           arca-test.csr copiado, pegalo en el paso 3

Listo. Ahora en ARCA, para homologación:

  1. Entrá con clave fiscal en
     https://auth.afip.gob.ar/contribuyente_/login.xhtml
  2. Abrí "WSASS - Autogestión Certificados Homologación" en Mis Servicios.
     Si no está, agregalo en Administrador de Relaciones → Adherir Servicio
     → ARCA → Servicios Interactivos → WSASS, y volvé a entrar. Va con tu
     clave fiscal de persona física, nivel 2 o superior: no es delegable.
  3. En el menú, "Nuevo Certificado":
       Nombre simbólico del DN:    facturasTest
       Solicitud de certificado:   pegá (ya está en tu portapapeles)
     Apretá "Crear DN y Obtener Certificado".
  4. El certificado sale en el cuadro de resultado, de
     -----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.
     Copialo entero y guardalo acá como arca-test.crt.
  5. En el menú, "Crear autorización a servicio":
       Nombre simbólico del DN a autorizar:   facturasTest
       CUIT representado:                     20123456786
       Servicio al que desea acceder:         wsfe - Facturación Electrónica
     Apretá "Crear Autorización de Acceso".

Cuando tengas el certificado, guardalo acá como arca-test.crt,
o pegalo con facturas-net cert, y corré:

  $ facturas-net check

Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,
ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.

""";

    public const string InitProduction = """
✓ arca-production.key    clave privada RSA 2048, permisos 0600
✓ arca-production.csr    CSR para ARCA, CN=facturas

Listo. Ahora en ARCA, para producción:

  1. Entrá con clave fiscal en
     https://auth.afip.gob.ar/contribuyente_/login.xhtml
  2. Abrí "Administración de Certificados Digitales" en Mis Servicios.
     Si no está, agregalo en Administrador de Relaciones → Nueva Relación
     → BUSCAR → Servicios Interactivos → Administración de Certificados
     Digitales → Confirmar, y volvé a entrar.
  3. Apretá "Agregar alias":
       Alias:                 facturasProduction
       Seleccionar archivo:   arca-production.csr
     Apretá "Agregar alias" para subirlo.
  4. En la lista, entrá con "Ver" y usá el icono "Descargar"
     para bajar el certificado (archivo CRT).
     Guardalo acá como arca-production.crt.
  5. Volvé a Administrador de Relaciones, "Nueva Relación":
       Servicio:        BUSCAR → Webservices → Facturación Electrónica
       Representante:   BUSCAR → el computador fiscal facturasProduction
     Apretá "Confirmar", revisá y volvé a apretar "Confirmar".

Cuando tengas el certificado, guardalo acá como arca-production.crt,
o pegalo con facturas-net cert, y corré:

  $ facturas-net check

Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,
ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.

""";

    public const string InitCsrPrinted = """
✓ arca-test.key          clave privada RSA 2048, permisos 0600
✓ arca-test.csr          CSR para ARCA, CN=facturas

Listo. Ahora en ARCA, para homologación:

  1. Entrá con clave fiscal en
     https://auth.afip.gob.ar/contribuyente_/login.xhtml
  2. Abrí "WSASS - Autogestión Certificados Homologación" en Mis Servicios.
     Si no está, agregalo en Administrador de Relaciones → Adherir Servicio
     → ARCA → Servicios Interactivos → WSASS, y volvé a entrar. Va con tu
     clave fiscal de persona física, nivel 2 o superior: no es delegable.
  3. En el menú, "Nuevo Certificado":
       Nombre simbólico del DN:    facturasTest
       Solicitud de certificado:   copiá esto entero:
       -----BEGIN CERTIFICATE REQUEST-----
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       <base64>
       -----END CERTIFICATE REQUEST-----
     Apretá "Crear DN y Obtener Certificado".
  4. El certificado sale en el cuadro de resultado, de
     -----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.
     Copialo entero y guardalo acá como arca-test.crt.
  5. En el menú, "Crear autorización a servicio":
       Nombre simbólico del DN a autorizar:   facturasTest
       CUIT representado:                     20123456786
       Servicio al que desea acceder:         wsfe - Facturación Electrónica
     Apretá "Crear Autorización de Acceso".

Cuando tengas el certificado, guardalo acá como arca-test.crt,
o pegalo con facturas-net cert, y corré:

  $ facturas-net check

Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,
ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.

""";

    public const string InitPasted = """
✓ arca-test.key          clave privada RSA 2048, permisos 0600
✓ arca-test.csr          CSR para ARCA, CN=facturas
✓ portapapeles           arca-test.csr copiado, pegalo en el paso 3

Listo. Ahora en ARCA, para homologación:

  1. Entrá con clave fiscal en
     https://auth.afip.gob.ar/contribuyente_/login.xhtml
  2. Abrí "WSASS - Autogestión Certificados Homologación" en Mis Servicios.
     Si no está, agregalo en Administrador de Relaciones → Adherir Servicio
     → ARCA → Servicios Interactivos → WSASS, y volvé a entrar. Va con tu
     clave fiscal de persona física, nivel 2 o superior: no es delegable.
  3. En el menú, "Nuevo Certificado":
       Nombre simbólico del DN:    facturasTest
       Solicitud de certificado:   pegá (ya está en tu portapapeles)
     Apretá "Crear DN y Obtener Certificado".
  4. El certificado sale en el cuadro de resultado, de
     -----BEGIN CERTIFICATE----- a -----END CERTIFICATE-----.
     Copialo entero y pegalo acá abajo.
  5. En el menú, "Crear autorización a servicio":
       Nombre simbólico del DN a autorizar:   facturasTest
       CUIT representado:                     20123456786
       Servicio al que desea acceder:         wsfe - Facturación Electrónica
     Apretá "Crear Autorización de Acceso".

Cuando tengas el certificado (paso 4), pegalo acá. Termina solo al ver
-----END CERTIFICATE-----. Ctrl-C para hacerlo después con
facturas-net cert.

> ✓ arca-test.crt          certificado guardado, vence 2027-09-07

Falta el paso 5 (la autorización a wsfe). Cuando esté:

  $ facturas-net check

Para tu app las variables son ARCA_TAX_ID, ARCA_ENVIRONMENT,
ARCA_CERTIFICATE_PEM y ARCA_PRIVATE_KEY_PEM.

""";

    public const string CertSaved = """
✓ arca-test.crt          certificado guardado, vence 2027-09-07

Después:

  $ facturas-net check

""";

}
