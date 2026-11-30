using System.Text;

namespace VoxAgents.UnitTests.Tools;

/// <summary>
/// Workspace temporário com fontes PowerBuilder no formato real de export.
///
/// <b>O que isto prova e o que não prova.</b> Os fontes são escritos à mão no
/// formato verificado de um export do PowerBuilder 22 — cabeçalho
/// <c>$PBExportHeader$</c>, <c>global type … from …</c>, blocos de evento e de
/// função, sintaxe de DataWindow. Isso valida as **ferramentas**: que o parser
/// reconhece o formato, que o path jail contém, que binário é recusado.
///
/// Não substitui um projeto legado real: variedade, tamanho e as construções
/// esquisitas que aparecem em base de vinte anos só o projeto real tem. Essa
/// validação depende do impedimento I-05a.
///
/// O PBL de teste é escrito com a assinatura real <c>HDR*</c> seguida de
/// "PowerBuilder" em UTF-16LE, confirmada nos arquivos do Tutorial do PB 22.
/// </summary>
internal sealed class PowerBuilderWorkspaceFixture : IDisposable
{
    internal string Root { get; }

    internal PowerBuilderWorkspaceFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), $"voxagents-pb-{Guid.NewGuid():N}");

        Directory.CreateDirectory(Path.Combine(Root, "src", "windows"));
        Directory.CreateDirectory(Path.Combine(Root, "src", "datawindows"));
        Directory.CreateDirectory(Path.Combine(Root, "src", "objects"));
        Directory.CreateDirectory(Path.Combine(Root, "lib"));

        WriteWindow();
        WriteUserObject();
        WriteDataWindow();
        WriteTarget();
        WriteBinaryLibrary("lib/sistema.pbl");
        WriteBinaryLibrary("src/objects/disfarcado.srw");
        WriteUtf16Source();
    }

    internal string Path_(params string[] parts) => Path.Combine([Root, .. parts]);

    private void WriteWindow() => File.WriteAllText(
        Path_("src", "windows", "w_cadastro_cliente.srw"),
        """
        $PBExportHeader$w_cadastro_cliente.srw
        $PBExportComments$Cadastro de clientes - manutencao
        forward
        global type w_cadastro_cliente from w_main
        end type
        type dw_cliente from u_dw within w_cadastro_cliente
        end type
        type cb_salvar from commandbutton within w_cadastro_cliente
        end type
        end forward

        global type w_cadastro_cliente from w_main
        integer width = 2834
        integer height = 1600
        string title = "Cadastro de Cliente"
        end type
        global w_cadastro_cliente w_cadastro_cliente

        type variables
        private n_cst_validacao in_validacao
        protected boolean ib_alterado = false
        end variables

        forward prototypes
        public function integer of_salvar ()
        public subroutine of_limpar ()
        private function boolean of_valida_documento (string as_documento)
        end prototypes

        public function integer of_salvar ();
        if not of_valida_documento(dw_cliente.GetItemString(1, "cpf")) then
            MessageBox("Aviso", "Documento invalido")
            return -1
        end if
        return dw_cliente.Update()
        end function

        public subroutine of_limpar ();
        dw_cliente.Reset()
        ib_alterado = false
        end subroutine

        private function boolean of_valida_documento (string as_documento);
        return in_validacao.of_valida_cpf(as_documento)
        end function

        on w_cadastro_cliente.create
        this.dw_cliente = create dw_cliente
        this.cb_salvar = create cb_salvar
        end on

        event open;
        in_validacao = create n_cst_validacao
        dw_cliente.SetTransObject(SQLCA)
        end event

        event close;
        destroy in_validacao
        end event

        type cb_salvar from commandbutton within w_cadastro_cliente
        integer x = 2400
        string text = "Salvar"
        end type

        event clicked;
        if of_salvar() = 1 then
            Close(parent)
        end if
        end event
        """);

    private void WriteUserObject() => File.WriteAllText(
        Path_("src", "objects", "n_cst_validacao.sru"),
        """
        $PBExportHeader$n_cst_validacao.sru
        forward
        global type n_cst_validacao from nonvisualobject
        end type
        end forward

        global type n_cst_validacao from nonvisualobject autoinstantiate
        end type

        forward prototypes
        public function boolean of_valida_cpf (string as_cpf)
        public function boolean of_valida_cnpj (string as_cnpj)
        end prototypes

        public function boolean of_valida_cpf (string as_cpf);
        if Len(as_cpf) <> 11 then return false
        return true
        end function

        public function boolean of_valida_cnpj (string as_cnpj);
        if Len(as_cnpj) <> 14 then return false
        return true
        end function
        """);

    private void WriteDataWindow() => File.WriteAllText(
        Path_("src", "datawindows", "d_cliente_lista.srd"),
        """
        $PBExportHeader$d_cliente_lista.srd
        release 22;
        datawindow(units=0 timer_interval=0 color=1073741824 processing=0)
        header(height=76 color="536870912")
        table(column=(type=long updatewhereclause=yes name=cliente_id dbname="cliente.id")
              column=(type=char(60) updatewhereclause=yes name=cliente_nome dbname="cliente.nome")
              column=(type=char(11) updatewhereclause=yes name=cliente_cpf dbname="cliente.cpf")
              column=(type=char(2) updatewhereclause=yes name=endereco_uf dbname="endereco.uf")
              retrieve="SELECT cliente.id, cliente.nome, cliente.cpf, endereco.uf FROM cliente, endereco WHERE cliente.id = endereco.cliente_id"
              )
        text(band=header alignment="2" text="Nome" border="0")
        column(band=detail id=2 alignment="0" tabsequence=10)
        """);

    private void WriteTarget() => File.WriteAllText(
        Path_("src", "sistema.pbt"),
        """
        Save Format v3.0(19990112)
        @begin Projects
         0 "0&p_sistema_exe&sistema.pbl";
        @end;
        appname "sistema";
        applib "sistema.pbl";
        LibList "sistema.pbl;..\lib\comum.pbl";
        type "pb";
        """);

    /// <summary>
    /// Escreve um binário com a assinatura real de biblioteca do PowerBuilder.
    /// Usado duas vezes: com extensão .pbl e com extensão .srw, para provar que a
    /// recusa é por conteúdo, não só por nome.
    /// </summary>
    private void WriteBinaryLibrary(string relativePath)
    {
        var header = new List<byte> { 0x48, 0x44, 0x52, 0x2A };  // "HDR*"
        header.AddRange(Encoding.Unicode.GetBytes("PowerBuilder"));
        header.AddRange(Enumerable.Repeat((byte)0x00, 64));

        File.WriteAllBytes(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)),
            [.. header]);
    }

    /// <summary>
    /// Fonte em UTF-16LE com BOM — formato em que o PowerBuilder costuma exportar.
    /// Lido como UTF-8, sairia intercalado com nulos e seria classificado binário.
    /// </summary>
    private void WriteUtf16Source() => File.WriteAllText(
        Path_("src", "objects", "f_calcula_juros.srf"),
        """
        $PBExportHeader$f_calcula_juros.srf
        global type f_calcula_juros from function_object
        end type

        forward prototypes
        global function decimal f_calcula_juros (decimal ad_valor, decimal ad_taxa)
        end prototypes

        global function decimal f_calcula_juros (decimal ad_valor, decimal ad_taxa);
        // Acentuação proposital: ação, mês, cálculo
        return ad_valor * ad_taxa
        end function
        """,
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Limpeza é conveniência, não parte do teste.
        }
    }
}
