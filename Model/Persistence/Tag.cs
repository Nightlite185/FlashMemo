namespace FlashMemo.Model.Persistence
{
    public class Tag: IEntity
    {
        public Tag(long id) => Id = id;
        public Tag(){}
        public long Id { get; set; }
        public long UserId { get; set; }
        public UserEntity User { get; set; } = null!;
        public ICollection<CardEntity> Cards { get; set; } = [];
        public string Name { get; set; } = null!;

        public override string ToString() => Name;

        internal static bool HasValidName(string name)
            => name.All(c => char.IsAscii(c) && !char.IsControl(c) && c != ',');
        
        public bool HasValidName() => HasValidName(Name);

        public static Tag CreateNew(string name, long userId)
        {
            if (!HasValidName(name))
                throw new ArgumentException("Tag names must use ASCII characters without commas.", nameof(name));

            return new()
            {
                UserId = userId,
                Name = name.Trim(),
            };
        }
    }
}