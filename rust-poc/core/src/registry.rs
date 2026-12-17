//! Porte de `Core/RegistryTweak.cs` + `BackupStore`. Mesma regra do app: todo ajuste guarda o valor anterior
//! (com o tipo, e se não existia) antes de mudar, e desfazer devolve o estado exato (BUG-013).

use serde::{Deserialize, Serialize};
use std::collections::HashMap;

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize, Deserialize)]
pub enum Hive {
    CurrentUser,
    LocalMachine,
}

impl Hive {
    pub fn name(self) -> &'static str {
        match self {
            Hive::CurrentUser => "HKCU",
            Hive::LocalMachine => "HKLM",
        }
    }
}

pub const REG_SZ: u32 = 1;
pub const REG_EXPAND_SZ: u32 = 2;
pub const REG_BINARY: u32 = 3;
pub const REG_DWORD: u32 = 4;
pub const REG_MULTI_SZ: u32 = 7;
pub const REG_QWORD: u32 = 11;

/// Valor do registro como o Windows guarda: código do tipo + bytes. Assim o backup devolve até tipos raros.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct RegValue {
    pub kind: u32,
    pub data: Vec<u8>,
}

impl RegValue {
    pub fn dword(v: u32) -> Self {
        Self { kind: REG_DWORD, data: v.to_le_bytes().to_vec() }
    }
    pub fn string(s: &str) -> Self {
        Self { kind: REG_SZ, data: s.encode_utf16().chain([0]).flat_map(|c| c.to_le_bytes()).collect() }
    }
    pub fn as_dword(&self) -> Option<u32> {
        (self.kind == REG_DWORD && self.data.len() == 4).then(|| u32::from_le_bytes([self.data[0], self.data[1], self.data[2], self.data[3]]))
    }
    pub fn as_string(&self) -> Option<String> {
        if self.kind != REG_SZ && self.kind != REG_EXPAND_SZ {
            return None;
        }
        let wide: Vec<u16> = self.data.chunks_exact(2).map(|c| u16::from_le_bytes([c[0], c[1]])).collect();
        let end = wide.iter().position(|&c| c == 0).unwrap_or(wide.len());
        Some(String::from_utf16_lossy(&wide[..end]))
    }
    pub fn display(&self) -> String {
        if let Some(v) = self.as_dword() {
            return format!("{v} (0x{v:x})");
        }
        if let Some(s) = self.as_string() {
            return format!("\"{s}\"");
        }
        format!("tipo {} ({} bytes)", self.kind, self.data.len())
    }
}

#[derive(Debug)]
pub enum RegError {
    AccessDenied(String),
    Other(String),
}

impl std::fmt::Display for RegError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            RegError::AccessDenied(m) => write!(f, "acesso negado: {m}"),
            RegError::Other(m) => write!(f, "{m}"),
        }
    }
}

pub type RegResult<T> = Result<T, RegError>;

/// Registro real ou, nos testes, em memória (como `IRegistryBackend` no C#).
pub trait RegistryBackend {
    fn key_exists(&self, hive: Hive, key: &str) -> bool;
    fn get_value(&self, hive: Hive, key: &str, name: &str) -> RegResult<Option<RegValue>>;
    fn set_value(&mut self, hive: Hive, key: &str, name: &str, value: &RegValue) -> RegResult<()>;
    fn delete_value(&mut self, hive: Hive, key: &str, name: &str) -> RegResult<()>;
    fn is_key_empty(&self, hive: Hive, key: &str) -> bool;
    fn delete_empty_key(&mut self, hive: Hive, key: &str) -> RegResult<()>;
}

#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct BackupEntry {
    pub tweak_id: String,
    pub hive: Hive,
    pub key_path: String,
    pub value_name: String,
    pub value_existed: bool,
    pub previous: Option<RegValue>,
    pub created_key_path: Option<String>,
    pub seq: u64,
}

/// Lista de backups. O primeiro original de cada valor nunca é trocado (`add_if_absent`).
#[derive(Default, Debug, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct BackupStore {
    pub entries: Vec<BackupEntry>,
    next_seq: u64,
}

impl BackupStore {
    pub fn add_if_absent(&mut self, mut e: BackupEntry) {
        let exists = self.entries.iter().any(|x| {
            x.tweak_id == e.tweak_id
                && x.hive == e.hive
                && x.key_path.eq_ignore_ascii_case(&e.key_path)
                && x.value_name.eq_ignore_ascii_case(&e.value_name)
        });
        if exists {
            return;
        }
        self.next_seq += 1;
        e.seq = self.next_seq;
        self.entries.push(e);
    }

    pub fn to_json(&self) -> String {
        serde_json::to_string_pretty(self).expect("backup serializável")
    }

    /// Schema fechado: campo desconhecido recusa o arquivo (BUG-038).
    pub fn from_json(json: &str) -> Result<Self, String> {
        serde_json::from_str(json).map_err(|e| format!("backup inválido: {e}"))
    }
}

pub struct RegistryTweak<B: RegistryBackend> {
    pub backend: B,
    pub store: BackupStore,
    pub dry_run: bool,
    pub log: Vec<String>,
}

impl<B: RegistryBackend> RegistryTweak<B> {
    pub fn new(backend: B, store: BackupStore, dry_run: bool) -> Self {
        Self { backend, store, dry_run, log: Vec::new() }
    }

    pub fn read(&self, hive: Hive, key: &str, name: &str) -> Option<RegValue> {
        self.backend.get_value(hive, key, name).ok().flatten()
    }

    pub fn set(&mut self, tweak_id: &str, hive: Hive, key: &str, name: &str, value: RegValue) -> RegResult<()> {
        let current = self.read(hive, key, name);
        let location = format!("{}\\{key}\\{name}", hive.name());
        if self.dry_run {
            let before = current.as_ref().map_or("(não existe)".to_string(), RegValue::display);
            self.log.push(format!("[SIMULAÇÃO] Registro {location}: {before} → {}", value.display()));
            return Ok(());
        }
        let created = self.first_missing_key(hive, key);
        self.store.add_if_absent(BackupEntry {
            tweak_id: tweak_id.into(),
            hive,
            key_path: key.into(),
            value_name: name.into(),
            value_existed: current.is_some(),
            previous: current,
            created_key_path: created,
            seq: 0,
        });
        self.backend.set_value(hive, key, name, &value)?;
        self.log.push(format!("Registro {location} definido como {}", value.display()));
        Ok(())
    }

    /// Desfaz um ajuste, do mais recente para o mais antigo. Retorna quantas entradas voltaram.
    pub fn restore(&mut self, tweak_id: &str) -> usize {
        let mut entries: Vec<BackupEntry> = self.store.entries.iter().filter(|e| e.tweak_id == tweak_id).cloned().collect();
        entries.sort_by(|a, b| b.seq.cmp(&a.seq));
        let mut restored = Vec::new();
        for e in &entries {
            let location = format!("{}\\{}\\{}", e.hive.name(), e.key_path, e.value_name);
            if self.dry_run {
                self.log.push(format!("[SIMULAÇÃO] Seria restaurado {location}"));
                continue;
            }
            let result = match (&e.previous, e.value_existed) {
                (Some(prev), true) => self.backend.set_value(e.hive, &e.key_path, &e.value_name, prev),
                _ => match self.backend.delete_value(e.hive, &e.key_path, &e.value_name) {
                    Ok(()) => match &e.created_key_path {
                        Some(root) => self.delete_empty_keys_up_to(e.hive, &e.key_path, root),
                        None => Ok(()),
                    },
                    Err(err) => Err(err),
                },
            };
            match result {
                Ok(()) => {
                    self.log.push(format!("Restaurado {location}"));
                    restored.push(e.seq);
                }
                Err(err) => self.log.push(format!("Falha ao restaurar {location}: {err}")),
            }
        }
        self.store.entries.retain(|e| !restored.contains(&e.seq));
        restored.len()
    }

    /// Apaga chaves criadas pelo app, da folha até a raiz criada, só se estiverem vazias.
    fn delete_empty_keys_up_to(&mut self, hive: Hive, key: &str, root: &str) -> RegResult<()> {
        let mut path = key.trim_end_matches('\\').to_string();
        let root = root.trim_end_matches('\\').to_ascii_lowercase();
        while path.len() >= root.len() && path.to_ascii_lowercase().starts_with(&root) {
            if !self.backend.is_key_empty(hive, &path) {
                return Ok(());
            }
            self.backend.delete_empty_key(hive, &path)?;
            match path.rfind('\\') {
                Some(i) => path.truncate(i),
                None => return Ok(()),
            }
        }
        Ok(())
    }

    fn first_missing_key(&self, hive: Hive, key: &str) -> Option<String> {
        let parts: Vec<&str> = key.split('\\').filter(|p| !p.is_empty()).collect();
        (1..=parts.len()).map(|i| parts[..i].join("\\")).find(|p| !self.backend.key_exists(hive, p))
    }
}

/// Registro em memória para os testes de lógica pura (como `InMemoryRegistry` no C#).
#[derive(Default)]
pub struct MemoryRegistry {
    pub keys: HashMap<(Hive, String), HashMap<String, RegValue>>,
}

impl MemoryRegistry {
    fn k(hive: Hive, key: &str) -> (Hive, String) {
        (hive, key.to_ascii_lowercase())
    }
}

impl RegistryBackend for MemoryRegistry {
    fn key_exists(&self, hive: Hive, key: &str) -> bool {
        self.keys.contains_key(&Self::k(hive, key))
    }
    fn get_value(&self, hive: Hive, key: &str, name: &str) -> RegResult<Option<RegValue>> {
        Ok(self.keys.get(&Self::k(hive, key)).and_then(|v| v.get(&name.to_ascii_lowercase()).cloned()))
    }
    fn set_value(&mut self, hive: Hive, key: &str, name: &str, value: &RegValue) -> RegResult<()> {
        let parts: Vec<&str> = key.split('\\').collect();
        for i in 1..=parts.len() {
            self.keys.entry(Self::k(hive, &parts[..i].join("\\"))).or_default();
        }
        self.keys.get_mut(&Self::k(hive, key)).expect("criada acima").insert(name.to_ascii_lowercase(), value.clone());
        Ok(())
    }
    fn delete_value(&mut self, hive: Hive, key: &str, name: &str) -> RegResult<()> {
        if let Some(v) = self.keys.get_mut(&Self::k(hive, key)) {
            v.remove(&name.to_ascii_lowercase());
        }
        Ok(())
    }
    fn is_key_empty(&self, hive: Hive, key: &str) -> bool {
        let lower = key.to_ascii_lowercase();
        let prefix = format!("{lower}\\");
        let no_values = self.keys.get(&(hive, lower)).is_none_or(|v| v.is_empty());
        no_values && !self.keys.keys().any(|(h, k)| *h == hive && k.starts_with(&prefix))
    }
    fn delete_empty_key(&mut self, hive: Hive, key: &str) -> RegResult<()> {
        self.keys.remove(&Self::k(hive, key));
        Ok(())
    }
}

/// Registro real do Windows pela crate oficial `windows-registry` (Microsoft). Nenhum `unsafe` neste arquivo.
#[cfg(windows)]
pub struct WindowsRegistry;

#[cfg(windows)]
const NOT_FOUND: u32 = 0x8007_0002;

#[cfg(windows)]
impl WindowsRegistry {
    fn root(hive: Hive) -> &'static windows_registry::Key {
        match hive {
            Hive::CurrentUser => windows_registry::CURRENT_USER,
            Hive::LocalMachine => windows_registry::LOCAL_MACHINE,
        }
    }
    fn open(hive: Hive, key: &str, write: bool) -> windows_registry::Result<windows_registry::Key> {
        let mut o = Self::root(hive).options();
        o.read().wow64_64();
        if write {
            o.write();
        }
        o.open(key)
    }
    fn map(e: windows_registry::Result<()>) -> RegResult<()> {
        e.map_err(|e| match e.code().0 as u32 {
            0x8007_0005 => RegError::AccessDenied(e.message()),
            _ => RegError::Other(e.message()),
        })
    }
    fn type_code(t: windows_registry::Type) -> u32 {
        use windows_registry::Type;
        match t {
            Type::U32 => REG_DWORD,
            Type::U64 => REG_QWORD,
            Type::String => REG_SZ,
            Type::ExpandString => REG_EXPAND_SZ,
            Type::MultiString => REG_MULTI_SZ,
            Type::Bytes => REG_BINARY,
            Type::Other(n) => n,
        }
    }
}

#[cfg(windows)]
impl RegistryBackend for WindowsRegistry {
    fn key_exists(&self, hive: Hive, key: &str) -> bool {
        Self::open(hive, key, false).is_ok()
    }
    fn get_value(&self, hive: Hive, key: &str, name: &str) -> RegResult<Option<RegValue>> {
        let k = match Self::open(hive, key, false) {
            Ok(k) => k,
            Err(e) if e.code().0 as u32 == NOT_FOUND => return Ok(None),
            Err(e) => return Err(RegError::Other(e.message())),
        };
        match k.get_value(name) {
            Ok(v) => Ok(Some(RegValue { kind: Self::type_code(v.ty()), data: v.to_vec() })),
            Err(e) if e.code().0 as u32 == NOT_FOUND => Ok(None),
            Err(e) => Err(RegError::Other(e.message())),
        }
    }
    fn set_value(&mut self, hive: Hive, key: &str, name: &str, value: &RegValue) -> RegResult<()> {
        let k = Self::root(hive).options().read().write().create().wow64_64().open(key).map_err(|e| RegError::Other(e.message()))?;
        Self::map(k.set_bytes(name, windows_registry::Type::from(value.kind), &value.data))
    }
    fn delete_value(&mut self, hive: Hive, key: &str, name: &str) -> RegResult<()> {
        match Self::open(hive, key, true) {
            Ok(k) => match k.remove_value(name) {
                Err(e) if e.code().0 as u32 == NOT_FOUND => Ok(()),
                r => Self::map(r),
            },
            Err(e) if e.code().0 as u32 == NOT_FOUND => Ok(()),
            Err(e) => Err(RegError::Other(e.message())),
        }
    }
    fn is_key_empty(&self, hive: Hive, key: &str) -> bool {
        match Self::open(hive, key, false) {
            Ok(k) => {
                let no_keys = k.keys().map(|mut i| i.next().is_none()).unwrap_or(false);
                let no_values = k.values().map(|mut i| i.next().is_none()).unwrap_or(false);
                no_keys && no_values
            }
            Err(_) => true,
        }
    }
    /// A crate só oferece RegDeleteTreeW (recursivo); por isso confere de novo que a chave está vazia antes.
    fn delete_empty_key(&mut self, hive: Hive, key: &str) -> RegResult<()> {
        if !self.is_key_empty(hive, key) {
            return Err(RegError::Other(format!("chave não está vazia: {key}")));
        }
        let Some((parent, leaf)) = key.rsplit_once('\\') else {
            return Err(RegError::Other("o app nunca apaga uma chave de primeiro nível".into()));
        };
        let p = Self::open(hive, parent, true).map_err(|e| RegError::Other(e.message()))?;
        Self::map(p.remove_tree(leaf))
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    const K: &str = r"Software\Teste\Sub";

    #[test]
    fn devolve_valor_anterior_com_o_tipo() {
        let mut mem = MemoryRegistry::default();
        mem.set_value(Hive::CurrentUser, K, "V", &RegValue::string("abc")).unwrap();
        let mut t = RegistryTweak::new(mem, BackupStore::default(), false);
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(1)).unwrap();
        assert_eq!(t.read(Hive::CurrentUser, K, "V").unwrap().as_dword(), Some(1));
        assert_eq!(t.restore("x"), 1);
        assert_eq!(t.read(Hive::CurrentUser, K, "V").unwrap().as_string().as_deref(), Some("abc"));
        assert!(t.store.entries.is_empty());
    }

    #[test]
    fn chave_criada_do_zero_e_apagada() {
        let mut mem = MemoryRegistry::default();
        mem.set_value(Hive::CurrentUser, "Software", "Outro", &RegValue::dword(9)).unwrap();
        let mut t = RegistryTweak::new(mem, BackupStore::default(), false);
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(1)).unwrap();
        assert_eq!(t.store.entries[0].created_key_path.as_deref(), Some(r"Software\Teste"));
        t.restore("x");
        assert!(!t.backend.key_exists(Hive::CurrentUser, r"Software\Teste"));
        assert!(t.backend.key_exists(Hive::CurrentUser, "Software"));
    }

    #[test]
    fn primeiro_original_nunca_e_trocado() {
        let mut t = RegistryTweak::new(MemoryRegistry::default(), BackupStore::default(), false);
        t.backend.set_value(Hive::CurrentUser, K, "V", &RegValue::dword(5)).unwrap();
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(1)).unwrap();
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(2)).unwrap();
        assert_eq!(t.store.entries.len(), 1);
        t.restore("x");
        assert_eq!(t.read(Hive::CurrentUser, K, "V").unwrap().as_dword(), Some(5));
    }

    #[test]
    fn simulacao_nao_escreve_e_diz_seria() {
        let mut t = RegistryTweak::new(MemoryRegistry::default(), BackupStore::default(), true);
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(1)).unwrap();
        assert!(t.read(Hive::CurrentUser, K, "V").is_none());
        assert!(t.store.entries.is_empty());
        assert!(t.log[0].starts_with("[SIMULAÇÃO]"));
    }

    #[test]
    fn backup_em_json_ida_e_volta_e_schema_fechado() {
        let mut t = RegistryTweak::new(MemoryRegistry::default(), BackupStore::default(), false);
        t.set("x", Hive::CurrentUser, K, "V", RegValue::dword(1)).unwrap();
        let back = BackupStore::from_json(&t.store.to_json()).unwrap();
        assert_eq!(back.entries, t.store.entries);
        assert!(BackupStore::from_json(r#"{"entries":[],"next_seq":0,"extra":1}"#).is_err());
    }
}
