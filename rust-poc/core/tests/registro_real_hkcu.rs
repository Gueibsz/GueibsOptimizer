//! Teste no registro REAL, mas só numa subchave de teste em HKCU criada e apagada aqui
//! (mesma regra dos testes xUnit do app). Nada fora de HKCU\Software\GueibsOptimizer-RustPoc-Teste-<id> é tocado.

#![cfg(windows)]

use gueibs_core::registry::*;
use std::time::{SystemTime, UNIX_EPOCH};

/// Cada teste tem a sua própria chave de primeiro nível (HKCU\Software\GueibsOptimizer-RustPoc-Teste-<id>).
/// Os testes rodam em paralelo; com uma chave-mãe dividida, a limpeza de um podia apagar a chave do outro.
struct Cleanup(String);
impl Drop for Cleanup {
    /// Apaga só a chave deste teste, mesmo se o teste falhar no meio.
    fn drop(&mut self) {
        if let Ok(sw) = windows_registry::CURRENT_USER.options().read().write().open("Software") {
            let _ = sw.remove_tree(&self.0);
        }
    }
}

fn unique_key() -> String {
    let n = SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos();
    format!("GueibsOptimizer-RustPoc-Teste-{}-{n}", std::process::id())
}

#[test]
fn backup_e_restauracao_no_registro_real() {
    let leaf = unique_key();
    let _guard = Cleanup(leaf.clone());
    let base = format!(r"Software\{leaf}");
    let existing = format!(r"{base}\Existe");
    let deep = format!(r"{base}\Nova\Mais\Funda");

    // Estado inicial: um valor de texto que vai ser trocado por DWORD.
    let mut setup = WindowsRegistry;
    setup.set_value(Hive::CurrentUser, &existing, "Valor", &RegValue::string("original")).unwrap();
    let antes = setup.get_value(Hive::CurrentUser, &existing, "Valor").unwrap().unwrap();

    let mut t = RegistryTweak::new(WindowsRegistry, BackupStore::default(), false);
    t.set("poc", Hive::CurrentUser, &existing, "Valor", RegValue::dword(1)).unwrap();
    t.set("poc", Hive::CurrentUser, &deep, "Novo", RegValue::dword(7)).unwrap();
    assert_eq!(t.read(Hive::CurrentUser, &existing, "Valor").unwrap().as_dword(), Some(1));
    assert_eq!(t.read(Hive::CurrentUser, &deep, "Novo").unwrap().as_dword(), Some(7));

    // O backup sobrevive a um "fechar e abrir" do app (ida e volta em JSON).
    let json = t.store.to_json();
    let mut t = RegistryTweak::new(WindowsRegistry, BackupStore::from_json(&json).unwrap(), false);
    assert_eq!(t.restore("poc"), 2);

    // Mesmo tipo e mesmos bytes; a chave criada do zero sumiu; a que já existia ficou.
    assert_eq!(t.read(Hive::CurrentUser, &existing, "Valor").unwrap(), antes);
    assert!(!t.backend.key_exists(Hive::CurrentUser, &format!(r"{base}\Nova")));
    assert!(t.backend.key_exists(Hive::CurrentUser, &existing));
}

#[test]
fn simulacao_nao_cria_nada_no_registro_real() {
    let leaf = unique_key();
    let _guard = Cleanup(leaf.clone());
    let key = format!(r"Software\{leaf}\Simulado");
    let mut t = RegistryTweak::new(WindowsRegistry, BackupStore::default(), true);
    t.set("poc", Hive::CurrentUser, &key, "V", RegValue::dword(1)).unwrap();
    assert!(!t.backend.key_exists(Hive::CurrentUser, &key));
    assert!(t.log[0].contains("(não existe)"));
}
