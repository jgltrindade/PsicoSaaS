import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';

interface FooterLink {
  label: string;
  /** Rota do app; sem ela, o link rola até a seção `anchor` desta página. */
  route?: string;
  anchor?: string;
}

/** Apresentação pública do produto (sem login). Conteúdo estático; a prévia usa dados fictícios. */
@Component({
  selector: 'app-landing-page',
  imports: [RouterLink],
  templateUrl: './landing.page.html',
  styleUrl: './landing.page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPage {
  private readonly document = inject(DOCUMENT);

  protected readonly year = new Date().getFullYear();

  protected readonly previewDays = [
    { n: 8, c: 3 },
    { n: 9, c: 4 },
    { n: 10, c: 4 },
    { n: 11, c: 3 },
    { n: 12, c: 3 },
    { n: 13, c: 0 },
    { n: 14, c: 5 },
  ];

  protected readonly steps = [
    { title: 'Preparar', text: 'O que a sessão anterior deixou anotado para hoje.' },
    { title: 'Sessão', text: 'Anotações e áudio, gravado só com a autorização do paciente.' },
    { title: 'Registro', text: 'Evolução clínica com salvamento automático e adendos justificados.' },
    { title: 'Concluir', text: 'Finalizar, marcar o retorno e gerar a cobrança.' },
  ];

  protected readonly features = [
    {
      label: 'Agenda',
      title: 'Dia, semana e mês, sem sobreposição.',
      text: 'Vários psicólogos e unidades na mesma grade, sempre no horário de Brasília.',
      wide: true,
      sage: false,
    },
    {
      label: 'Prontuário',
      title: 'O texto finalizado nunca é sobrescrito.',
      text: 'Correções entram como adendo, com justificativa.',
      wide: false,
      sage: true,
    },
    { label: 'Áudio', title: 'Criptografado antes de ser salvo.', text: 'Só psicólogos vinculados ouvem.', wide: false, sage: false },
    { label: 'Financeiro', title: 'Saldo por faixa de atraso.', text: 'Pagamentos parciais, estorno com motivo.', wide: false, sage: false },
    { label: 'WhatsApp', title: 'Lembrete de cobrança em um clique.', text: 'Conteúdo apenas administrativo.', wide: false, sage: false },
  ];

  protected readonly securityRules = [
    'Administração, recepção e financeiro não abrem prontuários nem áudios.',
    'Acesso clínico apenas aos pacientes vinculados a cada psicólogo.',
    'Cada organização isolada das demais, com auditoria de acessos.',
    'Auditoria sem senhas, tokens ou conteúdo clínico.',
  ];

  protected readonly footerColumns: { title: string; links: FooterLink[] }[] = [
    {
      title: 'Produto',
      links: [
        { label: 'Agenda', anchor: 'recursos' },
        { label: 'Prontuário', anchor: 'recursos' },
        { label: 'Financeiro', anchor: 'recursos' },
        { label: 'Atendimento em etapas', anchor: 'atendimento' },
      ],
    },
    {
      title: 'Clínicas',
      links: [
        { label: 'Equipe e papéis', anchor: 'comecar' },
        { label: 'Sigilo e auditoria', anchor: 'seguranca' },
      ],
    },
    {
      title: 'Acesso',
      links: [
        { label: 'Entrar', route: '/login' },
        { label: 'Criar organização', route: '/cadastro' },
        { label: 'Esqueci minha senha', route: '/esqueci-senha' },
      ],
    },
  ];

  /** Rola até a seção sem passar pelo roteador (o `<base href>` faria `#id` apontar para a raiz). */
  protected scrollTo(event: Event, id: string): void {
    event.preventDefault();
    const target = this.document.getElementById(id);
    if (!target) return;
    const reduce = this.document.defaultView?.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false;
    target.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'start' });
  }
}
